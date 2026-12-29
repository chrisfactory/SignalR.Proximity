using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>Any participant that the hub accepts cuts connections, and sees what is cut, with a contract like the others.</summary>
public class ConnectionsHubTests
{
    private static readonly TimeSpan[] Retry = [.. Enumerable.Repeat(TimeSpan.FromMilliseconds(50), 100)];

    /// <summary>The name given by the client stands for its authentication. "admin" may disconnect.</summary>
    private static Task<TestServer> StartAsync(bool protect = true) => TestServer.StartAsync(e =>
    {
        ((IApplicationBuilder)e).Use((http, next) =>
        {
            var name = http.Request.Headers["username"].FirstOrDefault() ?? http.Request.Query["username"].FirstOrDefault();
            if (name != null) http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, name)], "test"));
            return next(http);
        });
        ((IApplicationBuilder)e).UseAuthorization();
        e.MapProximity<ITestContract>();
        e.MapProximity<IOther>();
        var hub = e.MapProximityConnections();
        if (protect) hub.RequireAuthorization("disconnect");
    }, s =>
    {
        s.AddAuthentication("none").AddCookie("none", o =>
        {
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
        });
        s.AddAuthorization(o => o.AddPolicy("disconnect", p => p.RequireRole("admin", "node")));
        IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint());
    });

    private static Page<T> Open<T>(TestServer server, string? user)
    {
        var connection = server.Connect<T>(user, b => b.UseRetryPolicy(Retry));
        var page = new Page<T>(connection);
        connection.OnStateChanged(page.States.Enqueue);
        return page;
    }

    [Fact]
    public async Task A_remote_participant_cuts_a_user_and_everyone_who_follows_sees_it()
    {
        await using var server = await StartAsync();
        var (ada, other, bob) = (Open<ITestContract>(server, "ada"), Open<IOther>(server, "ada"), Open<ITestContract>(server, "bob"));
        await Task.WhenAll(ada.StartAsync(), other.StartAsync(), bob.StartAsync());
        var follower = new Follower();
        var program = server.Services.GetRequiredService<IProximityEndPoint>().Connect<IProximityConnections>();
        program.Client.Attach(follower);
        await program.StartAsync();
        var admin = await server.ConnectAsync<IProximityConnections>("admin");

        await admin.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.Disconnect());

        await Eventually.TrueAsync(() => ada.HasComeBack && other.HasComeBack && follower.Seen.Count == 1);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(["ada 2"], follower.Seen);
        Assert.False(bob.WasCut);
    }

    [Fact]
    public async Task Only_the_given_contracts_are_cut()
    {
        await using var server = await StartAsync();
        var (ada, other) = (Open<ITestContract>(server, "ada"), Open<IOther>(server, "ada"));
        await Task.WhenAll(ada.StartAsync(), other.StartAsync());
        var admin = await server.ConnectAsync<IProximityConnections>("admin");

        await admin.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.Disconnect(ContractName.Of<IOther>()));

        await Eventually.TrueAsync(() => other.HasComeBack);
        await Task.Delay(Eventually.Quiet);
        Assert.False(ada.WasCut);

        await admin.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.Disconnect(ContractName.Of<IOther>(), ContractName.Of<ITestContract>()));
        await Eventually.TrueAsync(() => ada.HasComeBack);
    }

    [Fact]
    public async Task A_group_or_everyone_can_be_cut()
    {
        await using var server = await StartAsync();
        var (red, left, nobody) = (Open<ITestContract>(server, "ada"), Open<ITestContract>(server, "bob"), Open<ITestContract>(server, null));
        await Task.WhenAll(red.StartAsync(), left.StartAsync(), nobody.StartAsync());
        await red.Connection.Client.JoinGroupsAsync("red");
        await left.Connection.Client.JoinGroupsAsync("red");
        await left.Connection.Client.QuitGroupsAsync("red");
        var follower = new Follower();
        var admin = await server.ConnectAsync<IProximityConnections>("admin");
        admin.Client.Attach(follower);

        await admin.Notifier.ToGroups("red").NotifyAndWaitAsync(c => c.Disconnect());
        await Eventually.TrueAsync(() => red.HasComeBack);
        await Task.Delay(Eventually.Quiet);
        Assert.False(left.WasCut);
        Assert.False(nobody.WasCut);

        await admin.Notifier.ToAll().NotifyAndWaitAsync(c => c.Disconnect());
        await Eventually.TrueAsync(() => left.HasComeBack && nobody.HasComeBack && follower.Seen.Count == 2);
        Assert.Equal(["ada 1", "ada,bob 3"], follower.Seen);
        // The one who asks is not cut.
        Assert.Equal(HubConnectionState.Connected, admin.State);
    }

    [Fact]
    public async Task Whoever_is_not_authorized_cannot_open_this_hub()
    {
        await using var server = await StartAsync();
        Assert.False(await server.Connect<IProximityConnections>("ada").StartAsync());

        // Nor anybody when the authorization was forgotten, except the program itself.
        await using var careless = await StartAsync(protect: false);
        var page = Open<ITestContract>(careless, "ada");
        await page.StartAsync();
        var admin = careless.Connect<IProximityConnections>("admin");
        await admin.StartAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => admin.Notifier.ToAll().NotifyAndWaitAsync(c => c.Disconnect()));
        Assert.False(page.WasCut);
        var program = careless.Services.GetRequiredService<IProximityEndPoint>().Connect<IProximityConnections>();
        await program.StartAsync();
        await program.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.Disconnect());
        await Eventually.TrueAsync(() => page.HasComeBack);
    }

    [Fact]
    public async Task What_the_hub_cannot_do_is_an_error()
    {
        await using var server = await StartAsync();
        var page = Open<ITestContract>(server, "ada");
        await page.StartAsync();
        var admin = await server.ConnectAsync<IProximityConnections>("admin");
        var ada = admin.Notifier.ToUsers("ada");

        await RefusedAsync("the list of contracts is empty", ada.NotifyAndWaitAsync(c => c.Disconnect([])));
        await RefusedAsync("no hub of this program serves the contract 'nothing'", ada.NotifyAndWaitAsync(c => c.Disconnect("nothing")));
        await RefusedAsync("no hub of this program serves", ada.NotifyAndWaitAsync(c => c.Disconnect(ContractName.Of<IProximityConnections>())));
        await RefusedAsync("only Disconnect can be asked", ada.NotifyAndWaitAsync(c => c.Disconnected(["ada"], 1)));
        await RefusedAsync("targets users, groups or everyone", admin.Notifier.ToOthers().NotifyAndWaitAsync(c => c.Disconnect()));
        Assert.False(page.WasCut);

        static async Task RefusedAsync(string reason, Task request) =>
            Assert.Contains(reason, (await Assert.ThrowsAsync<HubException>(() => request)).Message);
    }

    [Fact]
    public async Task The_connection_ends_with_the_session_that_opened_it()
    {
        await using var server = await TestServer.StartAsync(e =>
        {
            e.MapGet("/login", (HttpContext http) => http.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "admin")], "Cookies"))));
            // Options of the application are added to the ones of this hub.
            e.MapProximityConnections(p => p.ConfigureHttpConnection(o => o.ApplicationMaxBufferSize = 100_000)).RequireAuthorization();
        }, s =>
        {
            s.AddAuthentication("Cookies").AddCookie("Cookies", o => o.ExpireTimeSpan = TimeSpan.FromSeconds(2));
            s.AddAuthorization();
        });
        var cookies = new System.Net.CookieContainer();
        using var browser = new HttpClient(new HttpClientHandler { CookieContainer = cookies });
        await browser.GetAsync($"{server.Url}/login");
        var admin = server.Connect<IProximityConnections>(configureHttp: o => o.Cookies = cookies);
        Assert.True(await admin.StartAsync());

        await Eventually.TrueAsync(() => admin.State != HubConnectionState.Connected);
    }

    [Fact]
    public async Task The_contract_cannot_be_served_by_an_ordinary_hub()
    {
        Assert.Contains("MapProximityConnections", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TestServer.StartAsync(e => e.MapProximity<IProximityConnections>()))).Message);
    }

    [Fact]
    public async Task With_MessagePack_too()
    {
        await using var server = await TestServer.StartAsync(e => { e.MapProximity<ITestContract>(); e.MapProximity<IOther>(); e.MapProximityConnections(); }, s =>
        {
            s.AddSignalR().AddMessagePackProtocol();
            IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint(b => b.ConfigureHubConnectionBuilder(h => h.AddMessagePackProtocol())));
        });
        var page = Open<ITestContract>(server, "ada");
        await page.StartAsync();
        var follower = new Follower();
        var program = server.Services.GetRequiredService<IProximityEndPoint>().Connect<IProximityConnections>();
        program.Client.Attach(follower);
        await program.StartAsync();

        await program.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.Disconnect(ContractName.Of<ITestContract>()));

        await Eventually.TrueAsync(() => page.HasComeBack && follower.Seen.Count == 1);
        Assert.Equal(["ada 1"], follower.Seen);
    }

    [Fact]
    public async Task A_typescript_page_asks_and_follows()
    {
        await using var server = await StartAsync();
        var (ada, other) = (Open<ITestContract>(server, "ada"), Open<IOther>(server, "ada"));
        await Task.WhenAll(ada.StartAsync(), other.StartAsync());
        await using var node = await NodeClient.StartAsync(server.Url);

        await node.GetAsync("disconnect", "ada", new[] { ContractName.Of<IOther>() });
        await Eventually.TrueAsync(() => other.HasComeBack);
        Assert.False(ada.WasCut);
        await node.GetAsync("disconnect", "ada");

        await Eventually.TrueAsync(() => ada.HasComeBack && node.Named("disconnected").Length == 2);
        Assert.Equal(["""["ada"] 1""", """["ada"] 2"""], node.Named("disconnected").Select(e => $"{e.GetProperty("users")} {e.GetProperty("connections")}"));
    }

    public interface IOther { void Tell(string text); }

    /// <summary>Only writes the method that interests it.</summary>
    private sealed class Follower : IProximityConnections
    {
        public ConcurrentQueue<string> Seen { get; } = new();

        public void Disconnected(string[] users, int connections) => Seen.Enqueue($"{string.Join(",", users.Order())} {connections}");
    }

    private sealed class Page<T>(IConnection<T> connection)
    {
        public ConcurrentQueue<HubConnectionState> States { get; } = new();
        public IConnection<T> Connection => connection;
        public bool WasCut => States.Contains(HubConnectionState.Reconnecting);
        public bool HasComeBack => WasCut && connection.State == HubConnectionState.Connected;

        public async Task StartAsync() => Assert.True(await connection.StartAsync());
    }
}
