using System.Net;
using System.Net.WebSockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>How many connections a user may have at the same time.</summary>
public class ConnectionLimitTests
{
    public interface ISecond { void Text(string value); }

    public static TheoryData<HttpTransportType> Transports => [HttpTransportType.WebSockets, HttpTransportType.ServerSentEvents, HttpTransportType.LongPolling];

    private static Task<TestServer> StartAsync(int? everywhere = null, int? contract = null) => TestServer.StartAsync(e =>
    {
        e.MapProximity<ITestContract>(p => { if (contract is { } max) p.LimitConnectionsPerUser(max); });
        e.MapProximity<ISecond>();
        e.MapProximityMonitoring().AllowAnonymous();
    }, s =>
    {
        Hosting.IServiceCollectionExtensions.AddProximity(s, o => o.MaxConnectionsPerUser = everywhere);
        IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint());
    });

    private static IConnection<T> Connect<T>(TestServer server, string? user, HttpTransportType transport = HttpTransportType.WebSockets, bool keep = false) =>
        server.Connect<T>(user, b => { if (keep) b.KeepConnected(TimeSpan.FromMilliseconds(200)); else b.UseRetryPolicy([]); }, o => o.Transports = transport);

    private static async Task<HttpStatusCode> NegotiateAsync(TestServer server, string user, string more = "")
    {
        using var http = new HttpClient { DefaultRequestHeaders = { { "username", user } } };
        return (await http.PostAsync($"{server.Url}/{ContractName.Of<ITestContract>()}/negotiate?negotiateVersion=1{more}", null)).StatusCode;
    }

    [Theory]
    [MemberData(nameof(Transports))]
    public async Task Connections_opened_together_do_not_exceed_the_limit(HttpTransportType transport)
    {
        await using var server = await StartAsync(contract: 5);
        var all = Enumerable.Range(0, 20).Select(_ => Connect<ITestContract>(server, "ada", transport)).ToArray();

        var accepted = await Task.WhenAll(all.Select(c => c.StartAsync()));

        Assert.InRange(accepted.Count(a => a), 1, 5);
        // Those who come one by one take what is left, and no more.
        for (var i = 0; i < 6; i++)
            await Connect<ITestContract>(server, "ada", transport).StartAsync();
        Assert.Equal(HttpStatusCode.TooManyRequests, await NegotiateAsync(server, "ada"));
        Assert.Equal(HttpStatusCode.OK, await NegotiateAsync(server, "bob"));
        Assert.All(all.Zip(accepted).Where(c => c.Second), c => Assert.Equal(HubConnectionState.Connected, c.First.State));
    }

    [Theory]
    [MemberData(nameof(Transports))]
    public async Task A_connection_counts_once_and_gives_its_place_back(HttpTransportType transport)
    {
        await using var server = await StartAsync(everywhere: 1);

        for (var i = 0; i < 5; i++)
        {
            var ada = Connect<ITestContract>(server, "ada", transport);
            Assert.True(await ada.StartAsync());
            await ada.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("x"));
            Assert.False(await Connect<ITestContract>(server, "ada", transport).StartAsync());
            Assert.Equal(HubConnectionState.Connected, ada.State);
            await ada.StopAsync();
            await Eventually.TrueAsync(() => NegotiateAsync(server, "ada").Result == HttpStatusCode.OK, "The place is not given back.");
        }
    }

    [Theory]
    [InlineData(2, null, "TT|TS|SS", "TTT|TTS|TSS|SSS")]
    [InlineData(null, 2, "TT|TTS|TTSSS", "TTT|TTST")]
    [InlineData(3, 2, "TTS|TSS|SSS", "TTT|TTSS|SSST")]
    [InlineData(null, null, "TTTTTTSSSSSS", "")]
    public async Task The_limits_apply_alone_and_together(int? everywhere, int? contract, string accepted, string refused)
    {
        await using var server = await StartAsync(everywhere, contract);
        async Task<bool[]> OpenAsync(string sequence, string user)
        {
            var results = new List<bool>();
            foreach (var c in sequence)
                results.Add(c == 'T' ? await Connect<ITestContract>(server, user).StartAsync() : await Connect<ISecond>(server, user).StartAsync());
            return [.. results];
        }

        foreach (var sequence in accepted.Split('|', StringSplitOptions.RemoveEmptyEntries))
            Assert.All(await OpenAsync(sequence, "yes " + sequence), Assert.True);
        // Only the last one is in excess.
        foreach (var sequence in refused.Split('|', StringSplitOptions.RemoveEmptyEntries))
            Assert.Equal(new string('+', sequence.Length - 1) + "-", string.Concat((await OpenAsync(sequence, "no " + sequence)).Select(a => a ? '+' : '-')));
    }

    [Fact]
    public async Task A_refused_client_connects_by_itself_once_there_is_room()
    {
        await using var server = await StartAsync(contract: 1);
        var first = Connect<ITestContract>(server, "ada");
        Assert.True(await first.StartAsync());
        var second = Connect<ITestContract>(server, "ada", keep: true);
        var refusals = 0;
        second.OnRefused(_ => refusals++);

        var starting = second.StartAsync();
        await Task.Delay(600);
        Assert.False(starting.IsCompleted);
        await first.StopAsync();

        Assert.True(await starting.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(0, refusals);
        await second.StopAsync();
    }

    [Fact]
    public async Task A_refused_page_connects_by_itself_once_there_is_room()
    {
        await using var server = await StartAsync(contract: 1);
        // The name that the page gives.
        var first = Connect<ITestContract>(server, "node");
        Assert.True(await first.StartAsync());
        await using var page = await NodeClient.StartAsync(server.Url, keepConnected: true, waits: true);
        var starting = page.RunAsync("start");
        await Task.Delay(600);
        Assert.False(starting.IsCompleted);

        await first.StopAsync();

        Assert.False((await starting).TryGetProperty("error", out _));
        Assert.Equal("Connected", page.States.Last());
    }

    /// <summary>A script may open sockets and never speak: no hub ever sees them.</summary>
    [Fact]
    public async Task Sockets_that_say_nothing_count_until_they_close()
    {
        await using var server = await StartAsync(contract: 2);
        async Task<ClientWebSocket> OpenAsync()
        {
            var socket = new ClientWebSocket();
            socket.Options.SetRequestHeader("username", "ada");
            await socket.ConnectAsync(new Uri($"{server.Url.Replace("http", "ws")}/{ContractName.Of<ITestContract>()}"), default);
            return socket;
        }

        using var one = await OpenAsync();
        using var two = await OpenAsync();
        await Assert.ThrowsAsync<WebSocketException>(OpenAsync);
        Assert.Equal(HttpStatusCode.TooManyRequests, await NegotiateAsync(server, "ada"));
        one.Abort();

        await Eventually.TrueAsync(() => NegotiateAsync(server, "ada").Result == HttpStatusCode.OK, "The place is not given back.");
        Assert.True(await Connect<ITestContract>(server, "ada").StartAsync());
    }

    [Fact]
    public async Task A_name_given_to_a_negotiation_does_not_avoid_the_limit()
    {
        await using var server = await StartAsync(everywhere: 1);
        Assert.True(await Connect<ITestContract>(server, "ada").StartAsync());

        foreach (var more in new[] { "", "&id=", "&id=x", "&ID=x" })
            Assert.Equal(HttpStatusCode.TooManyRequests, await NegotiateAsync(server, "ada", more));
    }

    [Fact]
    public async Task The_program_and_visitors_without_a_name_are_not_counted()
    {
        await using var server = await StartAsync(everywhere: 1, contract: 1);
        for (var i = 0; i < 4; i++)
        {
            Assert.True(await Connect<ITestContract>(server, null).StartAsync());
            var local = server.Services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>(o => o.Headers["username"] = "ada");
            Assert.True(await local.StartAsync());
        }
        Assert.True(await Connect<ITestContract>(server, "ada").StartAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task A_limit_that_accepts_nobody_is_a_mistake(int max)
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => StartAsync(contract: max));
        Assert.Contains("MaxConnectionsPerUser", (await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(everywhere: max))).Message);
    }
}
