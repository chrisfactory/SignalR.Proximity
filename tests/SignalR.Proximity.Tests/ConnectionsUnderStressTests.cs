using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>What must hold for those who monitor and manage when clients, filters or options of the application are not ordinary.</summary>
public class ConnectionsUnderStressTests
{
    private static readonly TimeSpan[] Retry = [.. Enumerable.Repeat(TimeSpan.FromMilliseconds(50), 100)];

    private static Task<TestServer> StartAsync(Action<WebApplication> map, Action<IServiceCollection>? services = null) => TestServer.StartAsync(e => map((WebApplication)e), s =>
    {
        services?.Invoke(s);
        IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint());
    });

    private static async Task<IConnection<T>> ProgramAsync<T>(TestServer server, object? receiver = null) where T : class
    {
        var program = server.Services.GetRequiredService<IProximityEndPoint>().Connect<T>();
        if (receiver is T attached) program.Client.Attach(attached);
        Assert.True(await program.StartAsync());
        return program;
    }

    private static (IConnection<ITestContract> Connection, ConcurrentQueue<HubConnectionState> States) Page(TestServer server, string user)
    {
        var page = server.Connect<ITestContract>(user, b => b.UseRetryPolicy(Retry));
        var states = new ConcurrentQueue<HubConnectionState>();
        page.OnStateChanged(states.Enqueue);
        return (page, states);
    }

    [Fact]
    public async Task ReceiveOnly_also_restricts_these_hubs()
    {
        static bool IsAdmin(HubCallerContext c) => c.UserIdentifier == "admin";
        await using var server = await StartAsync(app =>
        {
            app.MapProximity<ITestContract>();
            app.MapProximityManagement(_ => "pc", p => p.ReceiveOnly(IsAdmin)).RequireAuthorization("anyone");
            app.MapProximityMonitoring(p => p.ReceiveOnly(IsAdmin)).RequireAuthorization("anyone");
        }, s => s.AddAuthorization(o => o.AddPolicy("anyone", p => p.RequireAssertion(_ => true))));
        var (ada, states) = Page(server, "ada");
        await ada.StartAsync();
        var (bob, screen) = (await server.ConnectAsync<IProximityManagement>("bob"), await server.ConnectAsync<IProximityMonitoring>("bob"));

        await Assert.ThrowsAsync<HubException>(() => bob.Notifier.ToAll().NotifyAndWaitAsync(c => c.Disconnect()));
        await Assert.ThrowsAsync<HubException>(() => bob.Notifier.ToAll().NotifyAndWaitAsync(c => c.DisconnectSession("pc")));
        await Assert.ThrowsAsync<HubException>(() => screen.Notifier.ToAll().NotifyAndWaitAsync(c => c.List()));
        Assert.DoesNotContain(HubConnectionState.Reconnecting, states);

        // The program is trusted, and so is whoever is recognized.
        await (await ProgramAsync<IProximityMonitoring>(server)).Notifier.ToAll().NotifyAndWaitAsync(c => c.List());
        await (await server.ConnectAsync<IProximityManagement>("admin")).Notifier.ToAll().NotifyAndWaitAsync(c => c.Disconnect());
        await Eventually.TrueAsync(() => states.Contains(HubConnectionState.Reconnecting));
    }

    [Fact]
    public async Task Whoever_is_about_to_be_refused_sees_nobody()
    {
        var gate = new Gate { Holds = c => c.Hub.GetType().Name == "MonitoringHub" };
        await using var server = await StartAsync(app => { app.MapProximity<ITestContract>(); app.MapProximityMonitoring(); },
            s => s.Configure<HubOptions>(o => o.AddFilter(gate)));
        await using var stranger = new HubConnectionBuilder().WithUrl($"{server.Url}/{ContractName.Of<IProximityMonitoring>()}").Build();
        var seen = new ConcurrentQueue<string>();
        foreach (var method in typeof(IProximityMonitoring).GetMethods())
            stranger.On(MethodDescriptor.GetMethodKey(method), [.. method.GetParameters().Select(p => p.ParameterType)], _ => { seen.Enqueue(method.Name); return Task.CompletedTask; });
        await stranger.StartAsync();
        await Eventually.TrueAsync(() => gate.Waiting == 1);

        var ada = await server.ConnectAsync<ITestContract>("ada");
        await ada.StopAsync();
        await Task.Delay(Eventually.Quiet);
        gate.Open();

        await Eventually.TrueAsync(() => stranger.State == HubConnectionState.Disconnected);
        Assert.Empty(seen);
    }

    [Fact]
    public async Task A_transport_that_hides_the_request_does_not_make_a_cut_last()
    {
        await using var server = await StartAsync(app =>
        {
            app.Use((http, next) => { http.Items.Clear(); return next(http); });
            app.MapProximity<ITestContract>();
            app.MapProximityManagement();
        });
        await (await ProgramAsync<IProximityManagement>(server)).Notifier.ToAll().NotifyAndWaitAsync(c => c.Disconnect());

        var (ada, states) = Page(server, "ada");
        Assert.True(await ada.StartAsync());
        await Task.Delay(Eventually.Quiet);

        Assert.Equal([HubConnectionState.Connecting, HubConnectionState.Connected], states);
    }

    [Theory]
    [InlineData("red", true)]
    [InlineData("blue", false)]
    public async Task Joining_a_group_while_it_is_cut_does_not_escape(string cut, bool isCut)
    {
        var (asked, answer) = (new TaskCompletionSource(), new TaskCompletionSource<bool>());
        await using var server = await StartAsync(app =>
        {
            app.MapProximity<ITestContract>(p => p.UseGroupPolicy(async _ => { asked.TrySetResult(); return await answer.Task; }));
            app.MapProximityManagement();
        });
        var (ada, states) = Page(server, "ada");
        await ada.StartAsync();
        var joining = ada.Client.JoinGroupsAsync("red");
        await asked.Task;

        await (await ProgramAsync<IProximityManagement>(server)).Notifier.ToGroups(cut).NotifyAndWaitAsync(c => c.Disconnect());
        answer.SetResult(true);

        try { await joining; } catch (Exception) when (isCut) { }
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(isCut, states.Contains(HubConnectionState.Reconnecting));
    }

    [Fact]
    public async Task A_connection_cut_while_it_was_being_opened_receives_nothing_from_its_hub()
    {
        var identity = new SlowIdentity();
        await using var server = await StartAsync(app => { app.MapProximity<GreetingHub, ITestContract>(); app.MapProximityManagement(); },
            s => s.AddSingleton<IUserIdProvider>(identity).AddSingleton(identity));
        var (ada, _) = Page(server, "ada");
        var start = ada.StartAsync();
        await Eventually.TrueAsync(() => identity.Count == 1);

        await (await ProgramAsync<IProximityManagement>(server)).Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.Disconnect());
        identity.Gate.Set();

        await start;
        await Eventually.TrueAsync(() => identity.Greeted.Count == 2);
        Assert.Equal([false, true], identity.Greeted);
    }

    [Fact]
    public async Task The_session_follows_the_identity()
    {
        await using var server = await StartAsync(app =>
        {
            app.MapProximity<ITestContract>();
            app.MapProximityManagement(c => c.User?.FindFirst("session")?.Value ?? "s1");
        }, s => s.Configure<HubOptions>(o => o.AddFilter(new Refresh())));
        var (ada, states) = Page(server, "ada");
        await ada.StartAsync();
        await ada.Client.JoinGroupsAsync("signed in again");
        var admin = await ProgramAsync<IProximityManagement>(server);

        await admin.Notifier.ToAll().NotifyAndWaitAsync(c => c.DisconnectSession("s1"));
        await Task.Delay(Eventually.Quiet);
        Assert.DoesNotContain(HubConnectionState.Reconnecting, states);

        await admin.Notifier.ToAll().NotifyAndWaitAsync(c => c.DisconnectSession("s2"));
        await Eventually.TrueAsync(() => states.Contains(HubConnectionState.Reconnecting));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_filter_of_the_application_that_fails_leaves_no_ghost(bool whenItOpens)
    {
        var screen = new Screen();
        await using var server = await StartAsync(app => { app.MapProximity<ITestContract>(); app.MapProximityMonitoring(); },
            // Before the filter of Proximity, as when AddProximity comes last.
            s => s.Insert(0, ServiceDescriptor.Singleton<IConfigureOptions<HubOptions>>(new ConfigureNamedOptions<HubOptions>(Options.DefaultName, o => o.AddFilter(new FailingFilter(whenItOpens))))));
        var program = await ProgramAsync<IProximityMonitoring>(server, screen);
        await using var ada = new HubConnectionBuilder().WithUrl($"{server.Url}/{ContractName.Of<ITestContract>()}?username=ada").Build();
        await ada.StartAsync();
        await Eventually.TrueAsync(() => screen.Seen.Contains("ada arrives"));

        await ada.StopAsync();

        await Eventually.TrueAsync(() => screen.Seen.Contains("ada leaves"));
        await program.Notifier.ToAll().NotifyAndWaitAsync(m => m.List());
        await Eventually.TrueAsync(() => screen.Lists.Count == 1);
        Assert.Empty(screen.Lists.Single());
    }

    [Fact]
    public async Task The_session_is_known_whichever_mapping_tells_it()
    {
        await using var server = await StartAsync(app =>
        {
            app.MapProximity<ITestContract>();
            app.MapProximityManagement(configureOptions: p => p.ReceiveOnly());
            app.MapProximityManagement(_ => "pc", p => p.UsePatternProvider((_, _) => "/admin"));
        });
        var (ada, states) = Page(server, "ada");
        await ada.StartAsync();

        await (await ProgramManagementAsync(server)).Notifier.ToAll().NotifyAndWaitAsync(c => c.DisconnectSession("pc"));

        await Eventually.TrueAsync(() => states.Contains(HubConnectionState.Reconnecting));
        await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(app =>
        {
            app.MapProximityManagement(_ => "a");
            app.MapProximityManagement(_ => "b", p => p.UsePatternProvider((_, _) => "/admin"));
        }));

        static Task<IConnection<IProximityManagement>> ProgramManagementAsync(TestServer server) => ProgramAsync<IProximityManagement>(server);
    }

    [Fact]
    public async Task A_stuck_screen_delays_nobody()
    {
        await using var server = await StartAsync(app =>
        {
            app.MapProximity<ITestContract>();
            app.MapProximityMonitoring().RequireAuthorization("anyone");
        }, s => s.AddAuthorization(o => o.AddPolicy("anyone", p => p.RequireAssertion(_ => true))));
        var ada = await server.ConnectAsync<ITestContract>("ada");
        for (var i = 0; i < 40; i++)
            await ada.Client.JoinGroupsAsync(new string((char)('A' + i % 26), 25_000) + i);
        var screen = new Screen();
        var program = await ProgramAsync<IProximityMonitoring>(server, screen);

        // Asks a million bytes, many times, and reads nothing.
        using var stuck = new ClientWebSocket();
        stuck.Options.SetBuffer(1024, 1024);
        await stuck.ConnectAsync(new Uri($"{server.Url.Replace("http", "ws")}/{ContractName.Of<IProximityMonitoring>()}"), default);
        await SendAsync("""{"protocol":"json","version":1}""");
        var list = MethodDescriptor.GetMethodKey(typeof(IProximityMonitoring).GetMethod(nameof(IProximityMonitoring.List), [])!);
        for (var i = 0; i < 40; i++)
            await SendAsync(JsonSerializer.Serialize(new { type = 1, target = "Interact", arguments = new object[] { new { Scope = new { Request = "Notify.All" }, Argument = list }, Array.Empty<object>() } }));
        await Task.Delay(1000);

        var bob = await server.ConnectAsync<ITestContract>("bob");
        await bob.StopAsync();
        await program.Notifier.ToAll().NotifyAndWaitAsync(m => m.List()).WaitAsync(TimeSpan.FromSeconds(5));
        await Eventually.TrueAsync(() => screen.Seen.Contains("bob leaves") && screen.Lists.Count == 1);

        Task SendAsync(string message) => stuck.SendAsync(Encoding.UTF8.GetBytes(message + '\u001e'), WebSocketMessageType.Text, true, default);
    }

    [Fact]
    public async Task The_json_options_of_the_application_do_not_change_what_is_shown()
    {
        await using var server = await StartAsync(app =>
        {
            app.MapProximity<ITestContract>();
            app.MapProximityMonitoring().RequireAuthorization("anyone");
        }, s =>
        {
            s.AddAuthorization(o => o.AddPolicy("anyone", p => p.RequireAssertion(_ => true)));
            s.Configure<JsonHubProtocolOptions>(o =>
            {
                o.PayloadSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
                o.PayloadSerializerOptions.Converters.Add(new DatesAsNumbers());
            });
        });
        var screen = new Screen();
        var remote = server.Connect<IProximityMonitoring>("screen");
        remote.Client.Attach(screen);
        await remote.StartAsync();
        var raw = await server.ConnectRawAsync<IProximityMonitoring>();
        var json = new TaskCompletionSource<JsonElement>();
        raw.On<JsonElement>(MethodDescriptor.GetMethodKey(typeof(IProximityMonitoring).GetMethod(nameof(IProximityMonitoring.Connected))!), c => json.TrySetResult(c));

        await server.ConnectAsync<ITestContract>();

        var shown = await json.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["connectionId", "userIdentifier", "contract", "connectedAt", "groups", "transport"], shown.EnumerateObject().Select(p => p.Name));
        Assert.Equal(JsonValueKind.Null, shown.GetProperty("userIdentifier").ValueKind);
        await Eventually.TrueAsync(() => screen.Changes.Count == 1);
        Assert.Equal(shown.GetProperty("connectedAt").GetDateTimeOffset(), screen.Changes.Single().ConnectedAt);
    }

    private sealed class DatesAsNumbers : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64());
        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) => writer.WriteNumberValue(value.ToUnixTimeSeconds());
    }

    private sealed class Screen : IProximityMonitoring
    {
        public ConcurrentQueue<string> Seen { get; } = new();
        public ConcurrentQueue<ProximityConnectionInfo> Changes { get; } = new();
        public ConcurrentQueue<ProximityConnectionInfo[]> Lists { get; } = new();
        public void Listed(ProximityConnectionInfo[] connections) => Lists.Enqueue(connections);
        public void Connected(ProximityConnectionInfo connection) { Changes.Enqueue(connection); Seen.Enqueue($"{connection.UserIdentifier} arrives"); }
        public void Disconnected(ProximityConnectionInfo connection, bool requested) => Seen.Enqueue($"{connection.UserIdentifier} leaves");
    }

    private sealed class Gate : IHubFilter
    {
        private readonly TaskCompletionSource _open = new();
        private int _waiting;
        public required Func<HubLifetimeContext, bool> Holds { get; init; }
        public int Waiting => Volatile.Read(ref _waiting);
        public void Open() => _open.TrySetResult();

        public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
        {
            if (Holds(context))
            {
                Interlocked.Increment(ref _waiting);
                await _open.Task;
            }
            await next(context);
        }
    }

    /// <summary>Does what SignalR does when the authentication of an open connection is refreshed.</summary>
    private sealed class Refresh : IHubFilter
    {
        public ValueTask<object?> InvokeMethodAsync(HubInvocationContext context, Func<HubInvocationContext, ValueTask<object?>> next)
        {
            if (context.Hub is ProximityHub<ITestContract>)
                context.Context.Features.Get<IConnectionUserFeature>()!.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("session", "s2")]));
            return next(context);
        }
    }

    private sealed class FailingFilter(bool whenItOpens) : IHubFilter
    {
        private static bool Concerns(HubLifetimeContext context) => context.Hub is ProximityHub<ITestContract>;

        public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
        {
            await next(context);
            if (whenItOpens && Concerns(context)) throw new InvalidOperationException("The filter fails.");
        }

        public Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next) =>
            !whenItOpens && Concerns(context) ? throw new InvalidOperationException("The filter fails.") : next(context, exception);
    }

    public sealed class SlowIdentity : IUserIdProvider
    {
        private int _count;
        public ManualResetEventSlim Gate { get; } = new();
        public int Count => Volatile.Read(ref _count);
        /// <summary>For each connection, whether its hub could still send to it.</summary>
        public ConcurrentQueue<bool> Greeted { get; } = new();

        public string? GetUserId(HubConnectionContext connection)
        {
            string? name = connection.GetHttpContext()!.Request.Headers["username"];
            if (name == null) return null; // the program of the hub
            Interlocked.Increment(ref _count);
            Gate.Wait(TimeSpan.FromSeconds(10));
            return name;
        }
    }

    public class GreetingHub(SlowIdentity identity) : ProximityHub<ITestContract>
    {
        public override Task OnConnectedAsync()
        {
            identity.Greeted.Enqueue(!Context.ConnectionAborted.IsCancellationRequested);
            return base.OnConnectedAsync();
        }
    }
}
