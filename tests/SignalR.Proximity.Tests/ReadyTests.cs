using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>A connection is ready once the server can reach it. Until then, whatever goes wrong is one failed attempt.</summary>
public class ReadyTests
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(50);

    private readonly string _address = KeepConnectedTests.FreeAddress();
    private readonly Network _network = new();
    private readonly BusyHub _busy = new();
    private readonly ConcurrentQueue<HubConnectionState> _states = new();
    private readonly TextReceiver _receiver = new();
    private readonly Retries _retries = new();
    private int _connected;

    private Task<TestServer> StartServerAsync(bool receiveOnly = false, IHubFilter? filter = null) => TestServer.StartAsync(
        e => e.MapProximity<ITestContract>(p => { if (receiveOnly) p.ReceiveOnly(); }),
        s =>
        {
            _busy.AddTo(s);
            s.AddSingleton<IUserIdProvider>(_network);
            s.AddSignalR(o =>
            {
                o.KeepAliveInterval = TimeSpan.FromMilliseconds(100);
                if (filter != null) o.AddFilter(filter);
            });
            IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint());
        }, address: _address);

    /// <summary>The program of the hub, which may send on any contract.</summary>
    private static async Task<IConnection<ITestContract>> ConnectProgramAsync(TestServer server, TextReceiver? receiver = null)
    {
        var program = server.Services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>();
        if (receiver != null) program.Client.Attach(receiver);
        Assert.True(await program.StartAsync());
        await program.Client.QuitGroupsAsync("none"); // the hub knows it
        return program;
    }

    /// <summary>A client that outlives the server.</summary>
    private IConnection<ITestContract> Connect(TimeSpan? serverTimeout = null)
    {
        var services = new ServiceCollection();
        IServiceCollectionExtensions.AddProximity(services, (_, p) => p.AddEndPoint(b =>
        {
            b.UseUrlBase(_address).ConfigureHubConnectionBuilder(h => { if (serverTimeout is { } t) h.WithServerTimeout(t); });
            b.Services.AddSingleton<IRetryPolicy>(_retries);
        }));
        var connection = services.BuildServiceProvider().GetRequiredService<IProximityEndPoint>().Connect<ITestContract>();
        connection.Client.Attach(_receiver);
        connection.OnStateChanged(_states.Enqueue);
        connection.OnConnected(() => { Interlocked.Increment(ref _connected); });
        return connection;
    }

    private Task HeldAsync(int count = 1) => Eventually.TrueAsync(() => _busy.Held.Length >= count, "The server did not hold the connection.");

    /// <summary>The server goes away while it holds connections.</summary>
    private async Task CrashAsync(TestServer server)
    {
        var end = server.DisposeAsync();
        await Task.Delay(100); // it no longer listens
        foreach (var id in _busy.Held) _network.Cut(id);
        _busy.Release();
        await end;
    }

    private static async Task SendsAsync(TestServer server, string text)
    {
        var program = await ConnectProgramAsync(server);
        await program.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text(text));
        await program.StopAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_is_sent_as_soon_as_the_connection_is_ready_arrives(bool receiveOnly)
    {
        await using var server = await StartServerAsync(receiveOnly);
        var program = await ConnectProgramAsync(server);
        _busy.Delay = TimeSpan.FromMilliseconds(500);
        var connection = Connect();
        connection.OnConnected(() => program.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("ready")));

        Assert.True(await connection.StartAsync());
        await program.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("started"));
        await Eventually.TrueAsync(() => _receiver.Received.Length == 2, $"Received after the start: {string.Join(", ", _receiver.Received)}.");
        _receiver.Clear();
        _network.Cut(connection.ConnectionId!);

        await Eventually.TrueAsync(() => _receiver.Received.Length == 1, "Nothing arrives after the cut.");
        Assert.Equal(2, _connected);
        await connection.StopAsync();
        await program.StopAsync();
    }

    [Fact]
    public async Task What_is_sent_as_soon_as_the_connection_is_back_arrives()
    {
        await using var server = await StartServerAsync();
        var program = await ConnectProgramAsync(server);
        var connection = Connect();
        Assert.True(await connection.StartAsync());
        await connection.Client.QuitGroupsAsync("none");
        connection.OnConnected(() => program.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("back")));
        _busy.Delay = TimeSpan.FromMilliseconds(500);

        _network.Cut(connection.ConnectionId!);

        await Eventually.TrueAsync(() => _receiver.Received.Length == 1, "Nothing arrives after the cut.");
        await connection.StopAsync();
        await program.StopAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_is_sent_as_soon_as_a_page_is_ready_arrives(bool receiveOnly)
    {
        await using var server = await StartServerAsync(receiveOnly);
        var program = await ConnectProgramAsync(server);
        _busy.Delay = TimeSpan.FromMilliseconds(500);
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true);

        await Eventually.TrueAsync(() => node.Named("connected").Length == 1);
        await program.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("first"));
        await Eventually.TrueAsync(() => node.Received.Length == 1, "Nothing arrives after the start.");
        _network.Cut(await node.GetAsync("connectionId"));

        await Eventually.TrueAsync(() => node.Named("connected").Length == 2);
        await program.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("second"));
        await Eventually.TrueAsync(() => node.Received.Length == 2, "Nothing arrives after the cut.");
        await program.StopAsync();
    }

    [Fact]
    public async Task What_is_sent_as_soon_as_a_page_is_back_arrives()
    {
        await using var server = await StartServerAsync();
        var program = await ConnectProgramAsync(server);
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true);
        await node.GetAsync("started");
        await node.GetAsync("quit", "none");
        _busy.Delay = TimeSpan.FromMilliseconds(500);

        _network.Cut(await node.GetAsync("connectionId"));

        await Eventually.TrueAsync(() => node.Named("connected").Length == 2);
        await program.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("back"));
        await Eventually.TrueAsync(() => node.Received.Length == 1, "Nothing arrives after the cut.");
        await program.StopAsync();
    }

    [Fact]
    public async Task A_connection_cut_before_it_is_ready_tells_it_once_when_it_comes_back()
    {
        await using var server = await StartServerAsync();
        var connection = Connect();
        _busy.Hold();
        var start = connection.StartAsync();
        await HeldAsync();

        _network.Cut(_busy.Held[0]);
        await HeldAsync(2);
        _network.Cut(_busy.Held[1]);
        await HeldAsync(3);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(0, _connected);
        Assert.False(start.IsCompleted);
        Assert.Equal(HubConnectionState.Connecting, connection.State);
        Assert.Equal([0, 1], _retries.Asked); // one loop, which goes on counting
        _busy.Release();

        Assert.True(await start.WaitAsync(Soon));
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(1, _connected);

        // The same after a cut, groups included.
        await connection.Client.JoinGroupsAsync("g");
        _busy.Hold();
        _network.Cut(connection.ConnectionId!);
        await HeldAsync(4);
        _network.Cut(_busy.Held[3]);
        await HeldAsync(5);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(HubConnectionState.Reconnecting, connection.State);
        Assert.Equal(1, _connected);
        _busy.Release();

        await Eventually.TrueAsync(() => _connected == 2);
        await connection.Notifier.ToGroups("g").NotifyAndWaitAsync(t => t.Text("group"));
        await Eventually.TrueAsync(() => _receiver.Received.Contains("group"));
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(2, _connected);
        Assert.Equal([HubConnectionState.Connecting, HubConnectionState.Connected, HubConnectionState.Reconnecting, HubConnectionState.Connected], _states);
        await connection.StopAsync();
    }

    [Fact]
    public async Task A_page_cut_before_it_is_ready_tells_it_once_when_it_comes_back()
    {
        await using var server = await StartServerAsync();
        _busy.Hold();
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true);
        await HeldAsync();

        _network.Cut(_busy.Held[0]);
        await HeldAsync(2);
        await Task.Delay(Eventually.Quiet);
        Assert.Empty(node.Named("connected"));
        Assert.Equal("Connecting", await node.GetAsync("state"));
        _busy.Release();

        await node.GetAsync("started");
        await Task.Delay(Eventually.Quiet);
        Assert.Single(node.Named("connected"));

        // The same after a cut, groups included.
        await node.GetAsync("join", "g");
        _busy.Hold();
        _network.Cut(await node.GetAsync("connectionId"));
        await HeldAsync(3);
        _network.Cut(_busy.Held[2]);
        await HeldAsync(4);
        await Task.Delay(Eventually.Quiet);
        Assert.Single(node.Named("connected"));
        var start = node.RunAsync("start"); // waits for the same moment
        await Task.Delay(Eventually.Quiet);
        Assert.False(start.IsCompleted);
        _busy.Release();

        Assert.False((await start).TryGetProperty("error", out var error), error.ToString());
        var program = await ConnectProgramAsync(server);
        await program.Notifier.ToGroups("g").NotifyAndWaitAsync(t => t.Text("group"));
        await Eventually.TrueAsync(() => node.Received.Length == 1);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(2, node.Named("connected").Length);
        Assert.Equal(["Connecting", "Connected", "Reconnecting", "Connected"], node.States);
        await program.StopAsync();
    }

    [Fact]
    public async Task A_server_that_does_not_answer_in_time_is_tried_again()
    {
        await using var server = await StartServerAsync();
        var connection = Connect(serverTimeout: TimeSpan.FromMilliseconds(600));
        _busy.Hold();
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true, serverTimeout: 600);
        var start = connection.StartAsync();

        await Eventually.TrueAsync(() => _busy.Held.Length >= 6);
        Assert.Equal((0, 0), (_connected, node.Named("connected").Length));
        _busy.Release();

        Assert.True(await start.WaitAsync(Soon));
        await node.GetAsync("started");

        // After a cut too, the connection does not stay between two states.
        _busy.Hold();
        var held = _busy.Held.Length;
        _network.Cut(connection.ConnectionId!);
        _network.Cut(await node.GetAsync("connectionId"));
        await Eventually.TrueAsync(() => _busy.Held.Length >= held + 6);
        Assert.Equal((1, 1), (_connected, node.Named("connected").Length));
        Assert.Equal((HubConnectionState.Reconnecting, "Reconnecting"), (connection.State, await node.GetAsync("state")));
        _busy.Release();

        await Eventually.TrueAsync(() => (_connected, node.Named("connected").Length) == (2, 2));
        await SendsAsync(server, "x");
        await Eventually.TrueAsync(() => (_receiver.Received.Length, node.Received.Length) == (1, 1));
        await Task.Delay(Eventually.Quiet);
        Assert.Equal((2, 2), (_connected, node.Named("connected").Length));
        await connection.StopAsync();
    }

    [Fact]
    public async Task A_server_that_comes_after_its_clients_is_found()
    {
        var connection = Connect();
        var start = connection.StartAsync();
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true);
        await Eventually.TrueAsync(() => _retries.Asked.Length >= 1); // Windows takes two seconds to refuse

        await using var server = await StartServerAsync();

        Assert.True(await start.WaitAsync(Soon));
        await node.GetAsync("started");
        await SendsAsync(server, "x");
        await Eventually.TrueAsync(() => (_receiver.Received.Length, node.Received.Length) == (1, 1));
        Assert.Equal((1, 1), (_connected, node.Named("connected").Length));
        Assert.Equal(Enumerable.Range(0, _retries.Asked.Length), _retries.Asked);
        await connection.StopAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_server_that_falls_before_the_clients_are_ready_is_waited_for(bool afterCut)
    {
        var server = await StartServerAsync();
        var connection = Connect();
        if (!afterCut) _busy.Hold();
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true);
        var start = connection.StartAsync();
        if (afterCut)
        {
            Assert.True(await start);
            await node.GetAsync("started");
            _busy.Hold();
            _network.Cut(connection.ConnectionId!);
            _network.Cut(await node.GetAsync("connectionId"));
        }
        await HeldAsync(2);
        var before = afterCut ? 1 : 0;

        await CrashAsync(server);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal((before, before), (_connected, node.Named("connected").Length));
        await using var next = await StartServerAsync();

        await Eventually.TrueAsync(() => (_connected, node.Named("connected").Length) == (before + 1, before + 1));
        Assert.True(await start.WaitAsync(Soon));
        await node.GetAsync("started");
        await SendsAsync(next, "x");
        await Eventually.TrueAsync(() => (_receiver.Received.Length, node.Received.Length) == (1, 1));
        await Task.Delay(Eventually.Quiet);
        Assert.Equal((before + 1, before + 1), (_connected, node.Named("connected").Length));
        await connection.StopAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Once_the_policy_gives_up_the_connection_is_disconnected_and_can_start_again(bool afterCut)
    {
        await using var server = await StartServerAsync();
        _retries.Count = 2;
        var connection = Connect();
        if (!afterCut) _busy.Hold();
        await using var node = await NodeClient.StartAsync(_address, delays: [50, 50]);
        var start = connection.StartAsync();
        if (afterCut)
        {
            Assert.True(await start);
            await node.GetAsync("started");
            _busy.Hold();
            _network.Cut(connection.ConnectionId!);
            _network.Cut(await node.GetAsync("connectionId"));
        }

        // Every attempt is accepted, then lost.
        var cut = 0;
        await Eventually.TrueAsync(() =>
        {
            for (var held = _busy.Held; cut < held.Length; cut++) _network.Cut(held[cut]);
            return _states.LastOrDefault() == HubConnectionState.Disconnected && node.States.LastOrDefault() == "Disconnected";
        }, $"{string.Join(" ", _states)}");

        if (!afterCut)
        {
            Assert.False(await start.WaitAsync(Soon));
            Assert.True((await node.RunAsync("started")).TryGetProperty("error", out _));
        }
        _busy.Release();
        var before = afterCut ? 1 : 0;
        Assert.Equal((before, before), (_connected, node.Named("connected").Length));
        Assert.True(await connection.StartAsync().WaitAsync(Soon));
        await node.GetAsync("start");
        await Task.Delay(Eventually.Quiet);
        Assert.Equal((before + 1, before + 1), (_connected, node.Named("connected").Length));
        await connection.StopAsync();
    }

    [Fact]
    public async Task A_hub_that_turns_connections_away_is_a_failed_attempt()
    {
        await using var server = await StartServerAsync(filter: new TurnsAway());
        _retries.Count = 3;
        var connection = Connect();
        await using var node = await NodeClient.StartAsync(_address, delays: [20, 20]);

        Assert.False(await connection.StartAsync().WaitAsync(Soon));
        Assert.True((await node.RunAsync("started")).TryGetProperty("error", out _));

        await Task.Delay(Eventually.Quiet);
        Assert.Equal((0, 0), (_connected, node.Named("connected").Length));
        Assert.Equal([0, 1, 2, 3], _retries.Asked);
        Assert.Equal([HubConnectionState.Connecting, HubConnectionState.Disconnected], _states);
        Assert.Equal(["Connecting", "Disconnected"], node.States);
    }

    [Fact]
    public async Task Stopping_ends_the_wait_and_the_next_start_is_told_once()
    {
        await using var server = await StartServerAsync();
        var connection = Connect();
        _busy.Hold();
        var start = connection.StartAsync();
        await HeldAsync();
        // The stop waits for it: the server answers meanwhile, but the application no longer wants the connection.
        var sent = connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("before the stop"));
        await Task.Delay(Eventually.Quiet);

        var stop = connection.StopAsync();
        Assert.False(await start.WaitAsync(Soon));
        _busy.Release();
        await sent.WaitAsync(Soon);
        await stop.WaitAsync(Soon);

        await Task.Delay(Eventually.Quiet);
        Assert.Equal(0, _connected);
        Assert.Equal(HubConnectionState.Disconnected, connection.State);
        Assert.Empty(_retries.Asked);
        Assert.True(await connection.StartAsync().WaitAsync(Soon));
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(1, _connected);
        await connection.StopAsync();
    }

    [Fact]
    public async Task Stopping_a_page_ends_the_wait_and_the_next_start_is_told_once()
    {
        await using var server = await StartServerAsync();
        var program = await ConnectProgramAsync(server, _receiver);
        _busy.Hold();
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true);
        await HeldAsync();
        await node.GetAsync("forget", "before the stop");
        await Task.Delay(Eventually.Quiet);

        await node.GetAsync("stopWithoutWaiting");
        Assert.Contains("stopped while it was starting", (await node.RunAsync("started")).GetProperty("error").GetString());
        _busy.Release();
        await Eventually.TrueAsync(() => _receiver.Received.Length == 1);
        await node.GetAsync("stop");

        await Task.Delay(Eventually.Quiet);
        Assert.Empty(node.Named("connected"));
        await node.GetAsync("start");
        await Task.Delay(Eventually.Quiet);
        Assert.Single(node.Named("connected"));
        Assert.Equal(["Connecting", "Disconnected", "Connecting", "Connected"], node.States);
        await program.StopAsync();
    }

    [Fact]
    public async Task Stopping_ends_the_attempts_that_follow_a_lost_wait()
    {
        await using var server = await StartServerAsync();
        var connection = Connect();
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true);
        Assert.True(await connection.StartAsync());
        await node.GetAsync("started");
        _busy.Hold();
        _network.Cut(connection.ConnectionId!);
        _network.Cut(await node.GetAsync("connectionId"));
        await HeldAsync(2);
        foreach (var id in _busy.Held) _network.Cut(id);
        await HeldAsync(4);

        await connection.StopAsync().WaitAsync(Soon);
        await node.GetAsync("stop");
        var held = _busy.Held.Length;
        _busy.Release();
        await Task.Delay(TimeSpan.FromSeconds(1));

        Assert.Equal(held, _busy.Held.Length);
        Assert.Equal((1, 1), (_connected, node.Named("connected").Length));
        Assert.Equal((HubConnectionState.Disconnected, "Disconnected"), (connection.State, await node.GetAsync("state")));
        Assert.DoesNotContain(node.Errors, e => e.Contains("could not come back"));
    }

    [Fact]
    public async Task Cancelling_the_only_start_closes_the_connection_but_not_that_of_another_start()
    {
        await using var server = await StartServerAsync();
        var connection = Connect();
        _busy.Hold();
        using var cancellation = new CancellationTokenSource();
        var (cancelled, other) = (connection.StartAsync(cancellation.Token), connection.StartAsync());
        await HeldAsync();
        await Task.Delay(Eventually.Quiet);
        Assert.False(cancelled.IsCompleted);

        cancellation.Cancel();
        Assert.False(await cancelled.WaitAsync(Soon));
        Assert.Equal(HubConnectionState.Connecting, connection.State);
        _busy.Release();
        Assert.True(await other.WaitAsync(Soon));
        await connection.StopAsync();

        _busy.Hold();
        using var alone = new CancellationTokenSource();
        var start = connection.StartAsync(alone.Token);
        await HeldAsync(2);
        await Task.Delay(Eventually.Quiet);
        alone.Cancel();
        Assert.False(await start.WaitAsync(Soon));
        Assert.Equal(HubConnectionState.Disconnected, connection.State);
        _busy.Release();
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(1, _connected);

        Assert.True(await connection.StartAsync().WaitAsync(Soon));
        await connection.StopAsync();
    }

    [Fact]
    public async Task Starting_a_connection_that_is_coming_back_waits_for_it_without_holding_the_caller()
    {
        await using var server = await StartServerAsync();
        _retries.Delay = TimeSpan.FromMilliseconds(1500);
        var connection = Connect();
        Assert.True(await connection.StartAsync());
        _network.Cut(connection.ConnectionId!);
        await Eventually.TrueAsync(() => connection.State == HubConnectionState.Reconnecting);

        var clock = Stopwatch.StartNew();
        var start = connection.StartAsync();
        Assert.InRange(clock.ElapsedMilliseconds, 0, 500);

        Assert.True(await start.WaitAsync(Soon));
        Assert.Equal(HubConnectionState.Connected, connection.State);
        await Eventually.TrueAsync(() => _connected == 2);
        await connection.StopAsync();
    }

    [Fact]
    public async Task What_is_sent_before_the_connection_is_ready_leaves_in_order()
    {
        await using var server = await StartServerAsync();
        var receiver = new TextReceiver();
        var program = await ConnectProgramAsync(server, receiver);
        var connection = Connect();
        connection.OnConnected(() => connection.Notifier.ToOthers().NotifyAsync(t => t.Text("ready")));
        _busy.Hold();
        var start = connection.StartAsync();
        await HeldAsync();
        await Task.Delay(Eventually.Quiet);

        for (var i = 0; i < 20; i++)
            await connection.Notifier.ToOthers().NotifyAsync(t => t.Text($"{i}"));
        await Task.Delay(Eventually.Quiet);
        _busy.Release();

        Assert.True(await start.WaitAsync(Soon));
        await Eventually.TrueAsync(() => receiver.Received.Length == 21);
        // The connection may be ready while the first ones are still leaving: only their own order counts.
        Assert.Equal(Enumerable.Range(0, 20).Select(i => $"{i}"), receiver.Received.Where(t => t != "ready"));
        await connection.StopAsync();
        await program.StopAsync();
    }

    [Fact]
    public async Task A_hub_that_refuses_every_call_is_still_reached()
    {
        await using var server = await StartServerAsync(filter: new RefusesCalls());
        await using var node = await NodeClient.StartAsync(_address);
        var connection = Connect();

        Assert.True(await connection.StartAsync().WaitAsync(Soon));

        await Eventually.TrueAsync(() => _connected == 1 && node.Named("connected").Length == 1);
        await connection.StopAsync();
    }

    [Fact]
    public async Task A_local_connection_waits_too()
    {
        await using var server = await StartServerAsync();
        _busy.Hold();
        var program = server.Services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>();
        program.Client.Attach(_receiver);
        program.OnStateChanged(_states.Enqueue);
        program.OnConnected(() => { Interlocked.Increment(ref _connected); });

        var start = program.StartAsync();
        await HeldAsync();
        await Task.Delay(Eventually.Quiet);
        Assert.False(start.IsCompleted);
        _busy.Release();
        Assert.True(await start.WaitAsync(Soon));
        await Eventually.TrueAsync(() => _connected == 1);
        await program.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("x"));

        await Eventually.TrueAsync(() => _receiver.Received.Length == 1);
        await program.StopAsync();
        await Eventually.TrueAsync(() => _states.Count == 3);
        Assert.Equal([HubConnectionState.Connecting, HubConnectionState.Connected, HubConnectionState.Disconnected], _states);
        Assert.Equal(1, _connected);
    }

    /// <summary>Tries again soon, and writes down what it is asked.</summary>
    private sealed class Retries : IRetryPolicy
    {
        private readonly ConcurrentQueue<int> _asked = new();

        public int Count { get; set; } = int.MaxValue;
        public TimeSpan Delay { get; set; } = Short;
        public int[] Asked => [.. _asked];

        public TimeSpan? NextRetryDelay(RetryContext retryContext)
        {
            _asked.Enqueue((int)retryContext.PreviousRetryCount);
            return retryContext.PreviousRetryCount < Count ? Delay : null;
        }
    }

    private sealed class TurnsAway : IHubFilter
    {
        public Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next) => throw new InvalidOperationException("not today");
    }

    private sealed class RefusesCalls : IHubFilter
    {
        public ValueTask<object?> InvokeMethodAsync(HubInvocationContext context, Func<HubInvocationContext, ValueTask<object?>> next) => throw new HubException("no calls");
    }
}
