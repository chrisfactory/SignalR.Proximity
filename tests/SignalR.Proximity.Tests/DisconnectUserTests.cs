using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>The server cuts the connections of a user, whose clients come back with the session they have by then.</summary>
public class DisconnectUserTests
{
    private static readonly TimeSpan[] Retry = [.. Enumerable.Repeat(TimeSpan.FromMilliseconds(50), 100)];

    [Fact]
    public async Task A_page_receives_nothing_after_the_sign_out_until_its_next_session()
    {
        await using var server = await TestServer.StartAsync(e =>
        {
            e.MapGet("/login/{name}", (string name, HttpContext http) => http.SignInAsync(new ClaimsPrincipal(
                new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, name)], "Cookies"))));
            e.MapGet("/logout", async (HttpContext http, IProximityEndPoint endPoint) =>
            {
                await http.SignOutAsync();
                var connections = endPoint.Connect<IProximityManagement>();
                await connections.StartAsync();
                await connections.Notifier.ToUsers(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!).NotifyAndWaitAsync(c => c.Disconnect());
                await connections.StopAsync();
            });
            e.MapProximityManagement();
            e.MapProximity<ITestContract>(p => p.ReceiveOnly()).RequireAuthorization();
        }, s =>
        {
            s.AddAuthentication("Cookies").AddCookie("Cookies");
            s.AddAuthorization();
            s.AddSingleton<IUserIdProvider, DefaultUserIdProvider>();
            IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint());
        });
        var program = server.Services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>();
        await program.StartAsync();
        // The cookies of one browser, shared by its pages and its connection.
        var cookies = new CookieContainer();
        using var browser = new HttpClient(new HttpClientHandler { CookieContainer = cookies }) { BaseAddress = new Uri(server.Url) };
        (await browser.GetAsync("/login/ada")).EnsureSuccessStatusCode();
        var received = new TextReceiver();
        var page = server.Connect<ITestContract>(configure: b => b.UseRetryPolicy(Retry), configureHttp: o => o.Cookies = cookies);
        page.Client.Attach(received);
        Assert.True(await page.StartAsync());
        await program.Notifier.ToUsers("ada").NotifyAndWaitAsync(t => t.Text("before"));
        await Eventually.TrueAsync(() => received.Received.Contains("before"));

        (await browser.GetAsync("/logout")).EnsureSuccessStatusCode();

        await program.Notifier.ToUsers("ada").NotifyAndWaitAsync(t => t.Text("after"));
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(HubConnectionState.Reconnecting, page.State);

        // Somebody else, in the same browser.
        (await browser.GetAsync("/login/bob")).EnsureSuccessStatusCode();
        await Eventually.TrueAsync(() => page.State == HubConnectionState.Connected);
        await program.Notifier.ToUsers("ada").NotifyAndWaitAsync(t => t.Text("for ada"));
        await program.Notifier.ToUsers("bob").NotifyAndWaitAsync(t => t.Text("for bob"));
        await Eventually.TrueAsync(() => received.Received.Contains("for bob"));
        Assert.Equal(["before", "for bob"], received.Received);
    }

    [Theory]
    [InlineData(HttpTransportType.WebSockets)]
    [InlineData(HttpTransportType.ServerSentEvents)]
    [InlineData(HttpTransportType.LongPolling)]
    public async Task All_the_connections_of_the_user_are_cut_and_come_back_and_no_other(HttpTransportType transport)
    {
        await using var server = await TestServer.StartAsync(e =>
        {
            e.MapProximity<ITestContract>();
            e.MapProximity<CarelessHub, IOtherContract>();
            e.MapProximityManagement();
        }, s => IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint()));
        // The program itself, under the name of the user.
        var program = server.Services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>(o => o.Headers["username"] = "ada");
        var ada = Connect<ITestContract>("ada");
        var again = Connect<ITestContract>("ada");
        var other = Connect<IOtherContract>("ada");
        var bob = Connect<ITestContract>("bob");
        var states = Enumerable.Range(0, 5).Select(_ => new ConcurrentQueue<HubConnectionState>()).ToArray();
        program.OnStateChanged(states[0].Enqueue);
        ada.OnStateChanged(states[1].Enqueue);
        again.OnStateChanged(states[2].Enqueue);
        other.OnStateChanged(states[3].Enqueue);
        bob.OnStateChanged(states[4].Enqueue);
        foreach (var start in new[] { program.StartAsync(), ada.StartAsync(), again.StartAsync(), other.StartAsync(), bob.StartAsync() })
            Assert.True(await start);

        await DisconnectAsync(server, "ada").WaitAsync(TimeSpan.FromSeconds(5));

        HubConnectionState[] kept = [HubConnectionState.Connecting, HubConnectionState.Connected];
        await Eventually.TrueAsync(() => states[1..4].All(s => s.Count == 4));
        await Task.Delay(Eventually.Quiet);
        Assert.All(states[1..4], s => Assert.Equal([.. kept, HubConnectionState.Reconnecting, HubConnectionState.Connected], s));
        Assert.Equal(kept, states[0]);
        Assert.Equal(kept, states[4]);
        var received = new TextReceiver();
        ada.Client.Attach(received);
        await program.Notifier.ToUsers("ada").NotifyAndWaitAsync(t => t.Text("still there"));
        await Eventually.TrueAsync(() => received.Received.Contains("still there"));

        IConnection<T> Connect<T>(string user) => server.Connect<T>(user, b => b.UseRetryPolicy(Retry), o => o.Transports = transport);
    }

    [Theory]
    [InlineData(HttpTransportType.WebSockets)]
    [InlineData(HttpTransportType.ServerSentEvents)]
    [InlineData(HttpTransportType.LongPolling)]
    [InlineData(HttpTransportType.WebSockets, "pc")]
    [InlineData(HttpTransportType.WebSockets, "phone")]
    public async Task A_connection_being_opened_does_not_escape(HttpTransportType transport, string? session = null)
    {
        using var identified = new SlowIdentity();
        await using var server = await TestServer.StartAsync(e => { e.MapProximity<ITestContract>(); e.MapProximityManagement(p => p.UseSession(_ => "pc")); }, s =>
        {
            s.AddSingleton<IUserIdProvider>(identified);
            IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint());
        });
        var page = server.Connect<ITestContract>("ada", b => b.UseRetryPolicy(Retry), o => o.Transports = transport);
        var states = new ConcurrentQueue<HubConnectionState>();
        page.OnStateChanged(states.Enqueue);
        var start = page.StartAsync();
        await Eventually.TrueAsync(() => identified.Count == 1);

        await DisconnectAsync(server, "ada", session);
        identified.Release();

        if (session == "phone")
        {
            // Another session of the same user.
            Assert.True(await start);
            await Task.Delay(Eventually.Quiet);
            Assert.Equal(1, identified.Count);
            return;
        }

        // Cut, then back for good: its new request began after the call.
        await start;
        await Eventually.TrueAsync(() => identified.Count == 2 && page.State == HubConnectionState.Connected);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(2, identified.Count);
        Assert.Equal(HubConnectionState.Connected, page.State);
    }

    [Fact]
    public async Task A_typescript_page_comes_back()
    {
        await using var server = await TestServer.StartAsync(e => { e.MapProximity<ITestContract>(); e.MapProximityManagement(); },
            s => IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint()));
        await using var node = await NodeClient.StartAsync(server.Url);

        await DisconnectAsync(server, "node").WaitAsync(TimeSpan.FromSeconds(5));

        await Eventually.TrueAsync(() => node.States.Length == 4);
        Assert.Equal(["Connecting", "Connected", "Reconnecting", "Connected"], node.States);
        var sender = await server.ConnectAsync<ITestContract>();
        await sender.Notifier.ToUsers("node").NotifyAndWaitAsync(t => t.Text("x"));
        await Eventually.TrueAsync(() => node.Received.Length == 1);
    }

    /// <summary>Asked by the program of the hub, to itself.</summary>
    private static async Task DisconnectAsync(TestServer server, string user, string? session = null)
    {
        var connections = server.Services.GetRequiredService<IProximityEndPoint>().Connect<IProximityManagement>();
        await connections.StartAsync();
        await connections.Notifier.ToUsers(user).NotifyAndWaitAsync(c => { if (session == null) c.Disconnect(); else c.DisconnectSession(session); });
        await connections.StopAsync();
    }

    public interface IOtherContract { void Tell(string text); }

    /// <summary>Does not call the base method.</summary>
    public class CarelessHub : ProximityHub<IOtherContract>
    {
        public override Task OnConnectedAsync() => Task.CompletedTask;
        public override Task OnDisconnectedAsync(Exception? exception) => Task.CompletedTask;
    }

    /// <summary>The identity is already read when the server is held.</summary>
    private sealed class SlowIdentity : IUserIdProvider, IDisposable
    {
        private readonly ManualResetEventSlim _gate = new();
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public string? GetUserId(HubConnectionContext connection)
        {
            string? name = connection.GetHttpContext()!.Request.Headers["username"];
            if (name == null) return null; // the program of the hub
            Interlocked.Increment(ref _count);
            _gate.Wait(TimeSpan.FromSeconds(10));
            return name;
        }

        public void Release() => _gate.Set();

        public void Dispose() => _gate.Dispose();
    }
}
