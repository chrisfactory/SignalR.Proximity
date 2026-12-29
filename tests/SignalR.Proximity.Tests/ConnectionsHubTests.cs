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

/// <summary>Any participant that the hubs accept sees or cuts the connections, with contracts like the others.</summary>
public class ConnectionsHubTests
{
    private static readonly TimeSpan[] Retry = [.. Enumerable.Repeat(TimeSpan.FromMilliseconds(50), 100)];

    /// <summary>The name given by the client stands for its authentication. "admin" may disconnect, "screen" may only watch.</summary>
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
        var (monitoring, management) = (e.MapProximityMonitoring(), e.MapProximityManagement(p => p.UseSession(c => c.GetHttpContext()!.Request.Headers["session"])));
        if (!protect) return;
        monitoring.RequireAuthorization("monitor");
        management.RequireAuthorization("disconnect");
    }, s =>
    {
        s.AddAuthentication("none").AddCookie("none", o =>
        {
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
        });
        s.AddAuthorization(o =>
        {
            o.AddPolicy("disconnect", p => p.RequireRole("admin", "node"));
            o.AddPolicy("monitor", p => p.RequireRole("screen", "node"));
        });
        IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint());
    });

    private static Page<T> Open<T>(TestServer server, string? user, string? session = null)
    {
        var connection = server.Connect<T>(user, b => b.UseRetryPolicy(Retry), o => { if (session != null) o.Headers["session"] = session; });
        var page = new Page<T>(connection);
        connection.OnStateChanged(page.States.Enqueue);
        return page;
    }

    /// <summary>Follows from the program of the hub.</summary>
    private static async Task<(Follower Follower, IConnection<IProximityMonitoring> Connection)> FollowAsync(TestServer server)
    {
        var follower = new Follower();
        var program = server.Services.GetRequiredService<IProximityEndPoint>().Connect<IProximityMonitoring>();
        program.Client.Attach(follower);
        Assert.True(await program.StartAsync());
        return (follower, program);
    }

    [Fact]
    public async Task A_remote_participant_cuts_a_user()
    {
        await using var server = await StartAsync();
        var (ada, other, bob) = (Open<ITestContract>(server, "ada"), Open<IOther>(server, "ada"), Open<ITestContract>(server, "bob"));
        await Task.WhenAll(ada.StartAsync(), other.StartAsync(), bob.StartAsync());
        var (follower, _) = await FollowAsync(server);
        var admin = await server.ConnectAsync<IProximityManagement>("admin");

        await admin.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.Disconnect());

        await Eventually.TrueAsync(() => ada.HasComeBack && other.HasComeBack && follower.Seen.Count == 4);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(["ada arrives", "ada arrives", "ada is cut", "ada is cut"], follower.Seen.Order());
        Assert.False(bob.WasCut);
    }

    [Fact]
    public async Task Those_who_monitor_see_who_comes_and_goes()
    {
        await using var server = await StartAsync();
        var screen = await server.ConnectAsync<IProximityMonitoring>("screen");
        var follower = new Follower();
        screen.Client.Attach(follower);
        var ada = Open<ITestContract>(server, "ada");

        await ada.StartAsync();
        var first = ada.Connection.ConnectionId;
        await ada.Connection.Client.JoinGroupsAsync("red");
        await ada.Connection.StopAsync();
        // Neither the program nor those who monitor and manage are shown.
        await FollowAsync(server);
        await (await server.ConnectAsync<IProximityManagement>("admin")).StopAsync();

        await Eventually.TrueAsync(() => follower.Seen.Count == 2);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(["ada arrives", "ada leaves"], follower.Seen);
        Assert.All(follower.Changes, c => AssertDescribes(first, c));
        Assert.Equal(["", "red"], follower.Changes.Select(c => string.Join(",", c.Groups)));
    }

    /// <summary>Clients come and go while the list is asked: nobody stays in it by mistake.</summary>
    [Fact]
    public async Task The_list_and_the_changes_arrive_in_order()
    {
        await using var server = await StartAsync();
        var (follower, program) = await FollowAsync(server);
        var coming = Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
        {
            for (var n = 0; n < 5; n++)
            {
                var page = Open<ITestContract>(server, $"user{i}");
                await page.StartAsync();
                if (n < 4) await page.Connection.StopAsync();
            }
        }));
        while (!coming.IsCompleted)
            await program.Notifier.ToAll().NotifyAndWaitAsync(c => c.List());
        await coming;

        await Eventually.TrueAsync(() => follower.Seen.Count(e => e.EndsWith("leaves")) == 32);
        var open = follower.Open.Keys.ToHashSet();
        await program.Notifier.ToAll().NotifyAndWaitAsync(c => c.List());
        await Eventually.TrueAsync(() => follower.Lists.Last().Length == 8);
        Assert.Equal(open, follower.Lists.Last().Select(c => c.ConnectionId).ToHashSet());
    }

    [Fact]
    public async Task Only_the_given_contracts_are_cut()
    {
        await using var server = await StartAsync();
        var (ada, other) = (Open<ITestContract>(server, "ada"), Open<IOther>(server, "ada"));
        await Task.WhenAll(ada.StartAsync(), other.StartAsync());
        var admin = await server.ConnectAsync<IProximityManagement>("admin");

        await admin.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.Disconnect(ContractName.Of<IOther>()));

        await Eventually.TrueAsync(() => other.HasComeBack);
        await Task.Delay(Eventually.Quiet);
        Assert.False(ada.WasCut);

        await admin.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.Disconnect(ContractName.Of<IOther>(), ContractName.Of<ITestContract>()));
        await Eventually.TrueAsync(() => ada.HasComeBack);
    }

    /// <summary>Several clients may have the same name.</summary>
    [Fact]
    public async Task Among_clients_with_the_same_name_only_the_right_one_is_cut()
    {
        await using var server = await StartAsync();
        var (pc, tab, phone, bob) = (Open<ITestContract>(server, "ada", "pc"), Open<IOther>(server, "ada", "pc"), Open<ITestContract>(server, "ada", "phone"), Open<ITestContract>(server, "bob"));
        await Task.WhenAll(pc.StartAsync(), tab.StartAsync(), phone.StartAsync(), bob.StartAsync());
        var kept = phone.Connection.ConnectionId;
        var admin = await server.ConnectAsync<IProximityManagement>("admin");

        await admin.Notifier.ToUsers("bob").NotifyAndWaitAsync(c => c.DisconnectSession("pc"));
        await admin.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.DisconnectSession("pc"));
        await Eventually.TrueAsync(() => pc.HasComeBack && tab.HasComeBack);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(kept, phone.Connection.ConnectionId);
        Assert.False(bob.WasCut);

        var current = pc.Connection.ConnectionId;
        await admin.Notifier.ToClients(kept!).NotifyAndWaitAsync(c => c.Disconnect());
        await Eventually.TrueAsync(() => phone.HasComeBack);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(current, pc.Connection.ConnectionId);
        Assert.NotEqual(kept, phone.Connection.ConnectionId);

        await RefusedAsync("the session is empty", admin.Notifier.ToAll().NotifyAndWaitAsync(c => c.DisconnectSession("")));
    }

    [Fact]
    public async Task The_hub_has_to_be_told_what_a_session_is()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximityManagement(), s => IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint()));
        var program = server.Services.GetRequiredService<IProximityEndPoint>().Connect<IProximityManagement>();
        await program.StartAsync();
        await RefusedAsync("call UseSession", program.Notifier.ToAll().NotifyAndWaitAsync(c => c.DisconnectSession("pc")));

        Assert.Contains("UseSession is for MapProximityManagement()", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.UseSession(_ => null))))).Message);
    }

    private static async Task RefusedAsync(string reason, Task request) =>
        Assert.Contains(reason, (await Assert.ThrowsAsync<HubException>(() => request)).Message);

    [Fact]
    public async Task A_group_or_everyone_can_be_cut()
    {
        await using var server = await StartAsync();
        var (red, left, nobody) = (Open<ITestContract>(server, "ada"), Open<ITestContract>(server, "bob"), Open<ITestContract>(server, null));
        await Task.WhenAll(red.StartAsync(), left.StartAsync(), nobody.StartAsync());
        await red.Connection.Client.JoinGroupsAsync("red");
        await left.Connection.Client.JoinGroupsAsync("red");
        await left.Connection.Client.QuitGroupsAsync("red");
        var (follower, _) = await FollowAsync(server);
        var admin = await server.ConnectAsync<IProximityManagement>("admin");

        await admin.Notifier.ToGroups("red").NotifyAndWaitAsync(c => c.Disconnect());
        await Eventually.TrueAsync(() => red.HasComeBack);
        await Task.Delay(Eventually.Quiet);
        Assert.False(left.WasCut);
        Assert.False(nobody.WasCut);

        await admin.Notifier.ToAll().NotifyAndWaitAsync(c => c.Disconnect());
        await Eventually.TrueAsync(() => left.HasComeBack && nobody.HasComeBack && follower.Seen.Count == 8);
        Assert.Equal([" is cut", "ada is cut", "ada is cut", "bob is cut"], follower.Seen.Where(e => e.EndsWith("cut")).Order());
        // The one who asks is not cut.
        Assert.Equal(HubConnectionState.Connected, admin.State);
    }

    [Fact]
    public async Task Whoever_is_not_authorized_cannot_open_these_hubs()
    {
        await using var server = await StartAsync();
        Assert.False(await server.Connect<IProximityManagement>("ada").StartAsync());
        Assert.False(await server.Connect<IProximityMonitoring>("ada").StartAsync());
        // Watching and disconnecting are two different rights.
        Assert.True(await server.Connect<IProximityMonitoring>("screen").StartAsync());
        Assert.False(await server.Connect<IProximityManagement>("screen").StartAsync());
        Assert.False(await server.Connect<IProximityMonitoring>("admin").StartAsync());

        // Nor anybody when the authorization was forgotten, except the program itself.
        await using var careless = await StartAsync(protect: false);
        var page = Open<ITestContract>(careless, "ada");
        await page.StartAsync();
        var admin = careless.Connect<IProximityManagement>("admin");
        await admin.StartAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => admin.Notifier.ToAll().NotifyAndWaitAsync(c => c.Disconnect()));
        Assert.False(page.WasCut);
        var program = careless.Services.GetRequiredService<IProximityEndPoint>().Connect<IProximityManagement>();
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
        var admin = await server.ConnectAsync<IProximityManagement>("admin");
        var ada = admin.Notifier.ToUsers("ada");

        await RefusedAsync("the list of contracts is empty", ada.NotifyAndWaitAsync(c => c.Disconnect([])));
        await RefusedAsync("no hub of this program serves the contract 'nothing'", ada.NotifyAndWaitAsync(c => c.Disconnect("nothing")));
        await RefusedAsync("no hub of this program serves", ada.NotifyAndWaitAsync(c => c.Disconnect(ContractName.Of<IProximityManagement>())));
        await RefusedAsync("targets users, groups, clients or everyone", admin.Notifier.ToOthers().NotifyAndWaitAsync(c => c.Disconnect()));
        var monitoring = (await FollowAsync(server)).Connection.Notifier;
        await RefusedAsync("only List can be asked", monitoring.ToAll().NotifyAndWaitAsync(c => c.Listed([])));
        await RefusedAsync("no hub of this program serves the contract 'nothing'", monitoring.ToAll().NotifyAndWaitAsync(c => c.List("nothing")));
        Assert.False(page.WasCut);
        // Groups are not about the contract.
        await admin.Client.JoinGroupsAsync("red");
        await admin.Client.QuitGroupsAsync();
    }

    [Fact]
    public async Task The_connection_ends_with_the_session_that_opened_it()
    {
        await using var server = await TestServer.StartAsync(e =>
        {
            e.MapGet("/login", (HttpContext http) => http.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "admin")], "Cookies"))));
            // Options of the application are added to the ones of this hub.
            e.MapProximityManagement(p => p.ConfigureHttpConnection(o => o.ApplicationMaxBufferSize = 100_000)).RequireAuthorization();
        }, s =>
        {
            s.AddAuthentication("Cookies").AddCookie("Cookies", o => o.ExpireTimeSpan = TimeSpan.FromSeconds(2));
            s.AddAuthorization();
        });
        var cookies = new System.Net.CookieContainer();
        using var browser = new HttpClient(new HttpClientHandler { CookieContainer = cookies });
        await browser.GetAsync($"{server.Url}/login");
        var admin = server.Connect<IProximityManagement>(configureHttp: o => o.Cookies = cookies);
        Assert.True(await admin.StartAsync());

        await Eventually.TrueAsync(() => admin.State != HubConnectionState.Connected);
    }

    [Fact]
    public async Task These_contracts_cannot_be_served_by_an_ordinary_hub()
    {
        Assert.Contains("call MapProximityManagement()", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TestServer.StartAsync(e => e.MapProximity<IProximityManagement>()))).Message);
        Assert.Contains("call MapProximityMonitoring()", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TestServer.StartAsync(e => e.MapProximity<IProximityMonitoring>()))).Message);
    }

    [Fact]
    public async Task With_MessagePack_too()
    {
        await using var server = await TestServer.StartAsync(e => { e.MapProximity<ITestContract>(); e.MapProximity<IOther>(); e.MapProximityMonitoring(); e.MapProximityManagement(); }, s =>
        {
            s.AddSignalR().AddMessagePackProtocol();
            IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint(b => b.ConfigureHubConnectionBuilder(h => h.AddMessagePackProtocol())));
        });
        var page = Open<ITestContract>(server, "ada");
        await page.StartAsync();
        var (follower, program) = await FollowAsync(server);
        var management = server.Services.GetRequiredService<IProximityEndPoint>().Connect<IProximityManagement>();
        await management.StartAsync();

        var first = page.Connection.ConnectionId;
        await management.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.Disconnect(ContractName.Of<ITestContract>()));

        await Eventually.TrueAsync(() => page.HasComeBack && follower.Seen.Count == 2);
        Assert.Equal(["ada arrives", "ada is cut"], follower.Seen.Order());
        AssertDescribes(first, follower.Changes.Single(c => c.ConnectionId == first));

        await program.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.List());
        await Eventually.TrueAsync(() => follower.Lists.Count == 1);
        AssertDescribes(page.Connection.ConnectionId, follower.Lists.Single().Single());
    }

    [Fact]
    public async Task A_typescript_page_asks_and_follows()
    {
        await using var server = await StartAsync();
        var (ada, other) = (Open<ITestContract>(server, "ada"), Open<IOther>(server, "ada"));
        await Task.WhenAll(ada.StartAsync(), other.StartAsync());
        await using var node = await NodeClient.StartAsync(server.Url);
        await node.GetAsync("monitor");

        await node.GetAsync("disconnect", "ada", new[] { ContractName.Of<IOther>() });
        await Eventually.TrueAsync(() => other.HasComeBack);
        Assert.False(ada.WasCut);
        await node.GetAsync("disconnect", "ada");

        await Eventually.TrueAsync(() => ada.HasComeBack && node.Named("left").Length == 3 && node.Named("arrived").Length == 3);
        Assert.All(node.Named("left"), e => Assert.True(e.GetProperty("requested").GetBoolean()));
        Assert.All(node.Named("arrived"), e => Assert.Equal("ada", e.GetProperty("connection").GetProperty("user").GetString()));

        var phone = Open<ITestContract>(server, "bob", "phone");
        await phone.StartAsync();
        await node.GetAsync("disconnectSession", "phone");
        await Eventually.TrueAsync(() => phone.HasComeBack);

        await node.GetAsync("list", "ada");
        await Eventually.TrueAsync(() => node.Named("listed").Length == 1);
        var listed = node.Named("listed")[0].GetProperty("connections").EnumerateArray().Single(c => c.GetProperty("contract").GetString() == ContractName.Of<ITestContract>());
        Assert.Equal(["connectionId", "user", "contract", "connectedAt", "groups", "transport"], listed.EnumerateObject().Select(p => p.Name));
        Assert.Equal(ada.Connection.ConnectionId, listed.GetProperty("connectionId").GetString());
        Assert.InRange(listed.GetProperty("connectedAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task The_connections_can_be_listed()
    {
        await using var server = await StartAsync();
        var (ada, other, bob) = (Open<ITestContract>(server, "ada"), Open<IOther>(server, "ada"), Open<ITestContract>(server, "bob"));
        await ada.StartAsync();
        await other.StartAsync();
        await bob.StartAsync();
        await ada.Connection.Client.JoinGroupsAsync("red", "blue");
        var (asking, following) = (new Follower(), new Follower());
        var screen = await server.ConnectAsync<IProximityMonitoring>("screen");
        screen.Client.Attach(asking);
        (await server.ConnectAsync<IProximityMonitoring>("screen")).Client.Attach(following);

        await screen.Notifier.ToAll().NotifyAndWaitAsync(c => c.List());
        await screen.Notifier.ToGroups("red").NotifyAndWaitAsync(c => c.List());
        await screen.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.List(ContractName.Of<IOther>()));

        await Eventually.TrueAsync(() => asking.Lists.Count == 3);
        var lists = asking.Lists.Select(l => l.Select(c => c.ConnectionId)).ToArray();
        Assert.Equal([ada.Connection.ConnectionId, other.Connection.ConnectionId, bob.Connection.ConnectionId], lists[0]);
        Assert.Equal([ada.Connection.ConnectionId], lists[1]);
        Assert.Equal([other.Connection.ConnectionId], lists[2]);
        var info = asking.Lists.First()[0];
        AssertDescribes(ada.Connection.ConnectionId, info);
        Assert.Equal(["blue", "red"], info.Groups);
        // Nobody was cut, and the others are not told.
        await Task.Delay(Eventually.Quiet);
        Assert.False(ada.WasCut);
        Assert.Empty(following.Lists);
    }

    private static void AssertDescribes(string? connectionId, ProximityConnectionInfo info)
    {
        Assert.Equal((connectionId, "ada", ContractName.Of<ITestContract>(), "WebSockets"), (info.ConnectionId, info.User, info.Contract, info.Transport));
        Assert.InRange(info.ConnectedAt, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow);
    }

    public interface IOther { void Tell(string text); }

    private sealed class Follower : IProximityMonitoring
    {
        public ConcurrentQueue<string> Seen { get; } = new();
        public ConcurrentQueue<ProximityConnectionInfo> Changes { get; } = new();
        public ConcurrentQueue<ProximityConnectionInfo[]> Lists { get; } = new();

        /// <summary>What a screen would show.</summary>
        public ConcurrentDictionary<string, ProximityConnectionInfo> Open { get; } = new();

        public void Listed(ProximityConnectionInfo[] connections)
        {
            Open.Clear();
            foreach (var connection in connections) Open[connection.ConnectionId] = connection;
            Lists.Enqueue(connections);
        }

        public void Connected(ProximityConnectionInfo connection)
        {
            Open[connection.ConnectionId] = connection;
            Changes.Enqueue(connection);
            Seen.Enqueue($"{connection.User} arrives");
        }

        public void Disconnected(ProximityConnectionInfo connection, bool requested)
        {
            Open.TryRemove(connection.ConnectionId, out _);
            Changes.Enqueue(connection);
            Seen.Enqueue($"{connection.User} {(requested ? "is cut" : "leaves")}");
        }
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
