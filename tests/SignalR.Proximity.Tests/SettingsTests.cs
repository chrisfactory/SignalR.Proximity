using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>What the application configures is what the connections use.</summary>
public class SettingsTests
{
    private const string DefaultPath = "/proximity.tests.contracts.itestcontract";

    private static IProximityEndPointProvider Provide(params Action<IProximityBuilder>[] configure)
    {
        var services = new ServiceCollection();
        foreach (var action in configure)
            IServiceCollectionExtensions.AddProximity(services, (_, p) => action(p));
        return services.BuildServiceProvider().GetRequiredService<IProximityEndPointProvider>();
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    /// <summary>As the sample of the professor: a name for everyone, then the one of a connection.</summary>
    [Theory]
    [InlineData(HubLocation.Local)]
    [InlineData(HubLocation.Remote)]
    public async Task A_header_given_twice_takes_the_last_value(HubLocation location)
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(), location: location);
        var sender = await server.ConnectAsync<ITestContract>("staff");
        var connection = server.Connect<ITestContract>("anonymous", b => b.ConfigureHttpConnection(o => o.Headers.Add("username", "everyone")), o => { o.Headers.Add("username", "nobody"); o.Headers.Add("UserName", "ada"); });
        var receiver = new TextReceiver();
        connection.Client.Attach(receiver);
        Assert.True(await connection.StartAsync());

        await sender.Notifier.ToUsers("ada").NotifyAndWaitAsync(t => t.Text("x"));

        await Eventually.TrueAsync(() => receiver.Received.Length == 1);
    }

    /// <summary>The paths of the hubs that the server maps.</summary>
    private static string[] PathsOf(TestServer server) => [.. server.Services.GetRequiredService<EndpointDataSource>().Endpoints
        .OfType<RouteEndpoint>().Select(e => e.RoutePattern.RawText!).Where(p => !p.EndsWith("/negotiate")).Order()];

    [Fact]
    public async Task Http_settings_add_up_those_of_the_end_point_first()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        var calls = new ConcurrentQueue<string>();
        var connection = server.Connect<ITestContract>(null, b => b
                .ConfigureHttpConnection(o => { calls.Enqueue("first"); o.Headers["x"] = "end point"; o.AccessTokenProvider = () => { calls.Enqueue("token"); return Task.FromResult<string?>("t"); }; })
                .ConfigureHttpConnection(_ => calls.Enqueue("second")),
            o => { calls.Enqueue("connection:" + o.Headers["x"]); });

        Assert.True(await connection.StartAsync());

        Assert.Equal(["first", "second", "connection:end point"], calls.Take(3));
        Assert.Contains("token", calls);
    }

    [Fact]
    public async Task Settings_of_the_hub_connection_add_up()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        var calls = new List<string>();

        var connection = server.Connect<ITestContract>(null, b => b
            .ConfigureHubConnectionBuilder(h => { calls.Add("first"); h.WithServerTimeout(TimeSpan.FromSeconds(12)); })
            .ConfigureHubConnectionBuilder(_ => calls.Add("second")));

        Assert.True(await connection.StartAsync());
        Assert.Equal(["first", "second"], calls);
    }

    [Fact]
    public void AddProximity_adds_up()
    {
        var provider = Provide(p => p.AddEndPoint("http://one"), p => p.AddEndPoint("two", "http://two"));

        Assert.NotNull(provider.Get());
        Assert.NotNull(provider.Get("two"));
        Assert.NotSame(provider.Get(), provider.Get("two"));
    }

    [Fact]
    public void An_end_point_that_is_missing_or_added_twice_is_named()
    {
        Assert.Contains("'other'", Assert.Throws<InvalidOperationException>(() => Provide(p => p.AddEndPoint("http://one")).Get("other")).Message);
        Assert.Throws<InvalidOperationException>(() => Provide(p => p.AddEndPoint("named", "http://one")).Get());
        Assert.Contains("'same'", Assert.Throws<InvalidOperationException>(() => Provide(p => p.AddEndPoint("same", "http://one"), p => p.AddEndPoint("same", "http://two")).Get("same")).Message);
    }

    [Fact]
    public async Task Both_sides_can_be_configured_from_a_file()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(Configuration(("PatternBase", "hubs"), ("PatternPostfix", "V2"))));
        var connection = Provide(p => p.AddEndPoint(Configuration(("UrlBase", server.Url), ("PatternBase", "/hubs"), ("PatternPostfix", "V2")))).Get().Connect<ITestContract>();

        Assert.Equal(["/hubs" + DefaultPath + ".v2"], PathsOf(server));
        Assert.True(await connection.StartAsync());
        await connection.StopAsync();
    }

    [Fact]
    public async Task Both_sides_can_choose_another_path()
    {
        await using var server = await TestServer.StartAsync(e =>
        {
            e.MapProximity<ITestContract>(p => p.UsePatternProvider((_, contract) => "/by-function/" + contract.ContractType.Name));
            e.MapProximity<ILegacyContract>(p => p.UsePatternProvider<Fixed>());
        });

        Assert.Equal(["/by-function/ITestContract", "/fixed"], PathsOf(server));
        Assert.True(await server.Connect<ITestContract>(null, b => b.UsePatternProvider((_, contract) => "/by-function/" + contract.ContractType.Name)).StartAsync());
        Assert.True(await server.Connect<ILegacyContract>(null, b => b.UsePatternProvider<Fixed>()).StartAsync());
        Assert.False(await server.Connect<ITestContract>().StartAsync());
    }

    [Fact]
    public async Task The_end_point_builds_the_path_of_the_hub()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(Configuration(("PatternBase", "a"), ("PatternPostfix", "b"), ("PatternMachineNamePostfix", "true"))));

        Assert.Equal([$"/a{DefaultPath}.b.{Environment.MachineName}".ToLowerInvariant()], PathsOf(server));
        Assert.True(await server.Connect<ITestContract>(null, b => b.UsePatternBase("a").UsePatternPostfix("b").UsePatternMachineNamePostfix(true)).StartAsync());
    }

    [Fact]
    public void By_default_the_attempts_end_after_about_ten_minutes()
    {
        IRetryPolicy? policy = null;
        Provide(p => p.AddEndPoint(b => policy = b.Services.BuildServiceProvider().GetRequiredService<IRetryPolicy>())).Get();
        var (total, count) = (TimeSpan.Zero, 0);

        while (policy!.NextRetryDelay(new RetryContext { PreviousRetryCount = count, ElapsedTime = total }) is { } delay && count++ < 10_000)
            total += delay;

        Assert.InRange(total, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15));
    }

    private sealed class Fixed : IPatternProvider
    {
        public string GetPattern() => "/fixed";
    }
}
