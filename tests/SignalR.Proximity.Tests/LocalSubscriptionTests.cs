using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>The program that hosts the hub subscribes to what its remote clients send.</summary>
public class LocalSubscriptionTests
{
    [Theory]
    [InlineData("All", true)]
    [InlineData("AllExcept", true)]
    [InlineData("Others", true)]
    [InlineData("Group", true)]
    [InlineData("OtherGroup", false)]
    [InlineData("OthersInGroup", true)]
    [InlineData("GroupExcept", true)]
    [InlineData("Client", false)]
    [InlineData("User", false)]
    public async Task The_program_receives_what_a_participant_receives(string scope, bool received)
    {
        await using var server = await StartAsync();
        var (local, receiver) = await SubscribeAsync(server);
        await local.Client.JoinGroupsAsync("g");
        var alice = await server.ConnectAsync<ITestContract>("alice");
        var bob = await server.ConnectAsync<ITestContract>("bob");

        var n = alice.Notifier;
        await (scope switch
        {
            "All" => n.ToAll(),
            "AllExcept" => n.ToAllExcept(bob.ConnectionId!),
            "Others" => n.ToOthers(),
            "Group" => n.ToGroups("g"),
            "OtherGroup" => n.ToGroups("h"),
            "OthersInGroup" => n.ToOthersInGroup("g"),
            "GroupExcept" => n.ToGroupExcept("g", bob.ConnectionId!),
            "Client" => n.ToClients(bob.ConnectionId!),
            "User" => n.ToUsers("bob"),
            _ => throw new ArgumentOutOfRangeException(nameof(scope)),
        }).NotifyAndWaitAsync(t => t.Text("x"));

        if (received)
            await Eventually.TrueAsync(() => receiver.Received.Length > 0);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(received ? ["alice:x"] : [], receiver.Received);
        await local.StopAsync();
    }

    [Fact]
    public async Task Simultaneous_senders_are_not_mixed_up()
    {
        await using var server = await StartAsync();
        var (local, receiver) = await SubscribeAsync(server);
        var users = Enumerable.Range(0, 8).Select(i => "user" + i).ToArray();
        var connections = await Task.WhenAll(users.Select(u => server.ConnectAsync<ITestContract>(u)));

        await Task.WhenAll(connections.SelectMany((c, i) => Enumerable.Range(0, 100).Select(_ => c.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text(users[i])))));

        await Eventually.TrueAsync(() => receiver.Received.Length == 800);
        Assert.All(receiver.Received, r => Assert.Equal(r.Split(':')[1], r.Split(':')[0]));
        Assert.Null(ProximitySender.Current);
        await local.StopAsync();
    }

    [Fact]
    public async Task A_message_without_sender_never_shows_the_one_of_another_message()
    {
        await using var server = await StartAsync();
        var (local, _) = await SubscribeAsync(server);
        var alice = await server.ConnectAsync<ITestContract>("alice");
        IConnection<ITestContract>? second = null;
        var receiver = SenderReceiver();
        // The second connection starts while a message of alice is received, hence in its context.
        local.Client.Attach(new TextReceiver(value =>
        {
            second = server.Services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>();
            second.Client.Attach(receiver);
            second.StartAsync().GetAwaiter().GetResult();
            return value;
        }));
        await alice.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("start"));
        await Eventually.TrueAsync(() => second?.ConnectionId != null);

        await server.Services.GetRequiredService<IHubContext<ProximityHub<ITestContract>>>().Clients.All.SendAsync("Void Text(System.String)", "x");

        await Eventually.TrueAsync(() => receiver.Received.Length == 1);
        Assert.Equal([":x"], receiver.Received);
        await second!.StopAsync();
        await local.StopAsync();
    }

    [Fact]
    public async Task An_error_in_a_subscriber_is_logged_and_disturbs_nobody()
    {
        var logs = new Logs();
        await using var server = await StartAsync(s => s.AddSingleton<ILoggerProvider>(logs));
        var local = server.Services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>();
        await local.StartAsync();
        var (second, remote) = (SenderReceiver(), new TextReceiver());
        local.Client.Attach(new TextReceiver(_ => throw new InvalidOperationException("subscriber failed")));
        local.Client.Attach(second);
        var client = await server.ConnectAsync<ITestContract>("alice");
        client.Client.Attach(remote);

        await client.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("1"));
        await client.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("2"));

        await Eventually.TrueAsync(() => second.Received.Length == 2 && remote.Received.Length == 2);
        await Eventually.TrueAsync(() => logs.Errors.Count(e => e.Contains("subscriber failed")) == 2);
        await local.StopAsync();
    }

    [Fact]
    public async Task A_remote_client_cannot_ask_for_the_senders()
    {
        await using var server = await StartAsync();
        var url = server.Url.TrimEnd('/') + "/" + typeof(ITestContract).FullName!.ToLowerInvariant();
        var builder = new HubConnectionBuilder().WithUrl(url);
        builder.Services.AddSingleton<IHubProtocol, Impostor>();
        await using var connection = builder.Build();

        var error = await Assert.ThrowsAnyAsync<Exception>(() => connection.StartAsync());

        Assert.Contains("proximity-local", error.ToString());
    }

    [Fact]
    public async Task The_json_protocol_of_the_application_can_be_the_one_of_Newtonsoft()
    {
        await using var server = await StartAsync(s => s.AddSignalR().AddNewtonsoftJsonProtocol());
        var (local, receiver) = await SubscribeAsync(server);
        var alice = await server.ConnectAsync<ITestContract>("alice");
        var remote = new TextReceiver();
        alice.Client.Attach(remote);

        await local.Notifier.ToOthers().NotifyAndWaitAsync(t => t.Text("from the server"));
        await alice.Notifier.ToOthers().NotifyAndWaitAsync(t => t.Text("from alice"));

        await Eventually.TrueAsync(() => remote.Received.Length == 1 && receiver.Received.Length == 1);
        Assert.Equal(["from the server"], remote.Received);
        Assert.Equal(["alice:from alice"], receiver.Received);
        await local.StopAsync();
    }

    [Fact]
    public async Task With_a_backplane_messages_arrive_without_their_sender()
    {
        await using var server = await StartAsync(s => s.AddSingleton(typeof(HubLifetimeManager<>), typeof(Backplane<>)));
        var (local, receiver) = await SubscribeAsync(server);
        var alice = await server.ConnectAsync<ITestContract>("alice");

        await alice.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("x"));

        await Eventually.TrueAsync(() => receiver.Received.Length == 1);
        Assert.Equal([":x"], receiver.Received);
        await local.StopAsync();
    }

    private static Task<TestServer> StartAsync(Action<IServiceCollection>? services = null) =>
        TestServer.StartAsync(e => e.MapProximity<ITestContract>(), s =>
        {
            IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint());
            services?.Invoke(s);
        });

    private static async Task<(IConnection<ITestContract>, TextReceiver)> SubscribeAsync(TestServer server)
    {
        var local = server.Services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>();
        Assert.True(await local.StartAsync());
        var receiver = SenderReceiver();
        local.Client.Attach(receiver);
        return (local, receiver);
    }

    private static TextReceiver SenderReceiver() => new(value => $"{ProximitySender.Current?.UserIdentifier}:{value}");

    /// <summary>Stands for Redis: what matters is that it is not the lifetime manager of SignalR.</summary>
    private sealed class Backplane<THub>(ILogger<DefaultHubLifetimeManager<THub>> logger) : HubLifetimeManager<THub> where THub : Hub
    {
        private readonly DefaultHubLifetimeManager<THub> _m = new(logger);
        public override Task AddToGroupAsync(string c, string g, CancellationToken t = default) => _m.AddToGroupAsync(c, g, t);
        public override Task OnConnectedAsync(HubConnectionContext c) => _m.OnConnectedAsync(c);
        public override Task OnDisconnectedAsync(HubConnectionContext c) => _m.OnDisconnectedAsync(c);
        public override Task RemoveFromGroupAsync(string c, string g, CancellationToken t = default) => _m.RemoveFromGroupAsync(c, g, t);
        public override Task SendAllAsync(string n, object?[] a, CancellationToken t = default) => _m.SendAllAsync(n, a, t);
        public override Task SendAllExceptAsync(string n, object?[] a, IReadOnlyList<string> e, CancellationToken t = default) => _m.SendAllExceptAsync(n, a, e, t);
        public override Task SendConnectionAsync(string c, string n, object?[] a, CancellationToken t = default) => _m.SendConnectionAsync(c, n, a, t);
        public override Task SendConnectionsAsync(IReadOnlyList<string> c, string n, object?[] a, CancellationToken t = default) => _m.SendConnectionsAsync(c, n, a, t);
        public override Task SendGroupAsync(string g, string n, object?[] a, CancellationToken t = default) => _m.SendGroupAsync(g, n, a, t);
        public override Task SendGroupExceptAsync(string g, string n, object?[] a, IReadOnlyList<string> e, CancellationToken t = default) => _m.SendGroupExceptAsync(g, n, a, e, t);
        public override Task SendGroupsAsync(IReadOnlyList<string> g, string n, object?[] a, CancellationToken t = default) => _m.SendGroupsAsync(g, n, a, t);
        public override Task SendUserAsync(string u, string n, object?[] a, CancellationToken t = default) => _m.SendUserAsync(u, n, a, t);
        public override Task SendUsersAsync(IReadOnlyList<string> u, string n, object?[] a, CancellationToken t = default) => _m.SendUsersAsync(u, n, a, t);
    }

    private sealed class Impostor(IOptions<JsonHubProtocolOptions> options) : IHubProtocol
    {
        private readonly JsonHubProtocol _json = new(options);
        public string Name => "proximity-local-json";
        public int Version => _json.Version;
        public Microsoft.AspNetCore.Connections.TransferFormat TransferFormat => _json.TransferFormat;
        public bool IsVersionSupported(int version) => _json.IsVersionSupported(version);
        public ReadOnlyMemory<byte> GetMessageBytes(HubMessage message) => _json.GetMessageBytes(message);
        public void WriteMessage(HubMessage message, System.Buffers.IBufferWriter<byte> output) => _json.WriteMessage(message, output);
        public bool TryParseMessage(ref System.Buffers.ReadOnlySequence<byte> input, IInvocationBinder binder, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out HubMessage? message) => _json.TryParseMessage(ref input, binder, out message);
    }

    private sealed class Logs : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Errors { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error) Errors.Enqueue($"{formatter(state, exception)} {exception}");
        }
        public void Dispose() { }
    }
}
