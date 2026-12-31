using SignalR.Proximity.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>Every way to write the same setting gives a connection that works.</summary>
public class OverloadTests
{
    public class CustomHub : ProximityHub<ITestContract> { }

    private sealed class Persistent : IRetryPolicy
    {
        public TimeSpan? NextRetryDelay(RetryContext retryContext) => TimeSpan.FromMilliseconds(50);
    }

    private static IConfiguration Settings(params (string Name, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Name, v => (string?)v.Value)).Build();

    private static ServiceProvider ClientOf(Action<IProximityBuilder> configure)
    {
        var services = new ServiceCollection();
        IServiceCollectionExtensions.AddProximity(services, (_, p) => configure(p));
        return services.BuildServiceProvider();
    }

    private static async Task AssertWorksAsync(IConnection<ITestContract> connection)
    {
        var receiver = new TextReceiver();
        connection.Client.Attach(receiver);
        Assert.True(await connection.StartAsync());
        await connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("x"));
        await Eventually.TrueAsync(() => receiver.Received.Length == 1);
        await connection.StopAsync();
    }

    [Theory]
    [InlineData("text")]
    [InlineData("uri")]
    [InlineData("name and text")]
    [InlineData("name and uri")]
    [InlineData("builder and uri")]
    [InlineData("settings")]
    [InlineData("name and settings")]
    public async Task An_end_point_is_added(string how)
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        var (uri, settings) = (new Uri(server.Url), Settings(("UrlBase", server.Url)));
        await using var client = ClientOf(p => _ = how switch
        {
            "text" => p.AddEndPoint(server.Url),
            "uri" => p.AddEndPoint(uri),
            "name and text" => p.AddEndPoint("name", server.Url),
            "name and uri" => p.AddEndPoint("name", uri),
            "builder and uri" => p.AddEndPoint(b => b.UseUrlBase(uri)),
            "settings" => p.AddEndPoint(settings),
            _ => p.AddEndPoint("name", settings),
        });
        var provider = client.GetRequiredService<IProximityEndPointProvider>();

        await AssertWorksAsync(how.StartsWith("name") ? provider.Connect<ITestContract>("name") : provider.Connect<ITestContract>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("options")]
    [InlineData("settings")]
    [InlineData("settings and options")]
    [InlineData("custom")]
    [InlineData("custom, options")]
    [InlineData("custom, settings")]
    [InlineData("custom, settings and options")]
    public async Task A_hub_is_mapped(string how)
    {
        var settings = Settings(("PatternBase", "base"));
        await using var server = await TestServer.StartAsync(e => _ = how switch
        {
            "" => e.MapProximity<ITestContract>(),
            "options" => e.MapProximity<ITestContract>(p => p.UsePatternProvider(Path)),
            "settings" => e.MapProximity<ITestContract>(settings),
            "settings and options" => e.MapProximity<ITestContract>(settings, p => p.UsePatternProvider(Path)),
            "custom" => e.MapProximity<CustomHub, ITestContract>(),
            "custom, options" => e.MapProximity<CustomHub, ITestContract>(p => p.UsePatternProvider(Path)),
            "custom, settings" => e.MapProximity<CustomHub, ITestContract>(settings),
            _ => e.MapProximity<CustomHub, ITestContract>(settings, p => p.UsePatternProvider(Path)),
        });

        await AssertWorksAsync(server.Connect<ITestContract>(null, (IProximityEndPointBuilder b) =>
        {
            if (how.Contains("settings")) b.UsePatternBase("base");
            if (how.Contains("options")) b.UsePatternProvider(Path);
        }));

        // The settings and the options both count.
        static string Path(ProximityConfigurationCore path, IContractDescriptor contract) => $"{path.PatternBase}/mine";
    }

    [Fact]
    public async Task A_retry_policy_is_given_by_its_type()
    {
        await using var server = await TestServer.StartAsync(e =>
        {
            e.MapProximity<ITestContract>();
            e.MapProximityManagement();
        }, s => IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint()));
        var ada = await server.ConnectAsync<ITestContract>("ada", b => b.UseRetryPolicy<Persistent>());
        var states = new System.Collections.Concurrent.ConcurrentQueue<HubConnectionState>();
        ada.OnStateChanged(state => { states.Enqueue(state); return Task.CompletedTask; });

        await SeveralServersTests.CutAsync(server, n => n.ToUsers("ada"));

        await Eventually.TrueAsync(() => states.Count == 2);
        Assert.Equal([HubConnectionState.Reconnecting, HubConnectionState.Connected], states);
        await ada.StopAsync();
    }

    [Theory]
    [InlineData("groups")]
    [InlineData("clients")]
    [InlineData("users")]
    public async Task Several_targets_are_disconnected_at_once(string what)
    {
        await using var server = await TestServer.StartAsync(e =>
        {
            e.MapProximity<ITestContract>();
            e.MapProximityManagement();
        }, s => IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint()));
        var (ada, bob, eve) = (await server.ConnectAsync<ITestContract>("ada"), await server.ConnectAsync<ITestContract>("bob"), await server.ConnectAsync<ITestContract>("eve"));
        await ada.Client.JoinGroupsAsync("red");
        await bob.Client.JoinGroupsAsync("blue");
        var ids = new[] { ada.ConnectionId!, bob.ConnectionId! };

        await SeveralServersTests.CutAsync(server, n => what switch { "groups" => n.ToGroups("red", "blue"), "clients" => n.ToClients(ids), _ => n.ToUsers("ada", "bob") });

        await Eventually.TrueAsync(() => ada.State == HubConnectionState.Disconnected && bob.State == HubConnectionState.Disconnected);
        Assert.Equal(HubConnectionState.Connected, eve.State);
    }

    /// <summary>A screen only implements what it shows.</summary>
    private sealed class Blank : IProximityMonitoring { }

    [Fact]
    public async Task A_screen_may_ignore_what_it_does_not_show()
    {
        var logs = new SendingTests.AllLogs();
        await using var server = await TestServer.StartAsync(e =>
        {
            e.MapProximity<ITestContract>();
            e.MapProximityMonitoring();
        }, s => IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint()), logs: logs);
        var screen = server.Services.GetRequiredService<IProximityEndPoint>().Connect<IProximityMonitoring>();
        screen.Client.Attach(new Blank());
        Assert.True(await screen.StartAsync());

        var ada = await server.ConnectAsync<ITestContract>("ada");
        await screen.Notifier.ToAll().NotifyAndWaitAsync(m => m.List());
        await screen.Notifier.ToAll().NotifyAndWaitAsync(m => m.List(ContractName.Of<ITestContract>()));
        await ada.StopAsync();
        await Task.Delay(Eventually.Quiet);

        Assert.Empty(logs.Problems);
        await screen.StopAsync();
    }
}
