using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>NotifyAsync does not wait: order, errors and stop. Runs on a remote hub, then on a local one.</summary>
public abstract class NotifyTests(HubLocation location)
{
    private readonly Logs _application = new();
    private readonly ConcurrentQueue<Exception> _errors = new();

    private Task<TestServer> StartAsync() => TestServer.StartAsync(e => e.MapProximity<ITestContract>(), location: location, logs: _application);

    private async Task<(IConnection<ITestContract> Connection, TextReceiver Receiver)> ConnectAsync(TestServer server)
    {
        var connection = await server.ConnectAsync<ITestContract>();
        var receiver = new TextReceiver();
        connection.Client.Attach(receiver);
        return (connection, receiver);
    }

    [Fact]
    public async Task Everything_leaves_in_order_even_when_the_connection_stops_at_once()
    {
        await using var server = await StartAsync();
        var (_, receiver) = await ConnectAsync(server);
        var sender = await server.ConnectAsync<ITestContract>();

        for (var i = 0; i < 1000; i++)
            _ = sender.Notifier.ToAll().NotifyAsync(t => { t.Text($"{i}a"); t.Text($"{i}b"); });
        await sender.StopAsync();

        await Eventually.TrueAsync(() => receiver.Received.Length == 2000);
        Assert.Equal(Enumerable.Range(0, 1000).SelectMany(i => new[] { $"{i}a", $"{i}b" }), receiver.Received);
        Assert.Empty(_application.Errors);
    }

    [Fact]
    public async Task Both_methods_and_the_groups_share_the_same_order()
    {
        await using var server = await StartAsync();
        var (connection, receiver) = await ConnectAsync(server);

        for (var i = 0; i < 50; i++)
        {
            await connection.Client.JoinGroupsAsync("g");
            _ = connection.Notifier.ToGroups("g").NotifyAsync(t => t.Text("first"));
            await connection.Notifier.ToGroups("g").NotifyAndWaitAsync(t => t.Text("second"));
            _ = connection.Notifier.ToGroups("g").NotifyAsync(t => t.Text("third"));
            await connection.Client.QuitGroupsAsync("g");
            _ = connection.Notifier.ToGroups("g").NotifyAsync(t => t.Text("out"));
        }
        await connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("end"));

        await Eventually.TrueAsync(() => receiver.Received.LastOrDefault() == "end");
        Assert.Equal([.. Enumerable.Repeat(new[] { "first", "second", "third" }, 50).SelectMany(x => x), "end"], receiver.Received);
    }

    [Fact]
    public async Task Errors_go_to_the_logger_of_the_application_and_the_next_ones_leave()
    {
        await using var server = await StartAsync();
        var (connection, receiver) = await ConnectAsync(server);
        var loop = new Everything { Raw = JsonSerializer.SerializeToElement(1) };
        loop.Parent = loop;

        await connection.Notifier.ToAll().NotifyAsync(t => t.All(loop, null));
        await connection.Notifier.ToGroups("g", null!).NotifyAsync(t => t.Text("refused"));
        await connection.Notifier.ToAll().NotifyAsync(t => t.Text("next"));
        await connection.StopAsync();
        await connection.Notifier.ToAll().NotifyAsync(t => t.Text("closed"));

        await Eventually.TrueAsync(() => _application.Errors.Length == 3);
        Assert.Collection(_application.Errors.Select(e => e.Error),
            e => Assert.IsType<JsonException>(e), e => Assert.IsType<HubException>(e), e => Assert.IsType<InvalidOperationException>(e));
        Assert.All(_application.Errors, e => Assert.Contains(typeof(ITestContract).FullName!, e.Message));
        Assert.Equal(["next"], receiver.Received);
    }

    [Fact]
    public async Task An_error_the_caller_waits_for_is_not_logged()
    {
        await using var server = await StartAsync();
        var (connection, _) = await ConnectAsync(server);

        await Assert.ThrowsAsync<HubException>(() => connection.Notifier.ToGroups("g", null!).NotifyAndWaitAsync(t => t.Text("refused")));
        await connection.StopAsync();

        Assert.Empty(_application.Errors);
    }

    [Fact]
    public async Task SetLogger_replaces_the_logger_of_the_application_for_one_connection()
    {
        await using var server = await StartAsync();
        var (withCallback, _) = await ConnectAsync(server);
        var (withLogger, _) = await ConnectAsync(server);
        var (other, _) = await ConnectAsync(server);
        var own = new Logs();
        Assert.True(await withCallback.StartAsync(config => config.Notifier.SetLogger(_errors.Enqueue)));
        Assert.True(await withLogger.StartAsync(config => config.Notifier.SetLogger(own.CreateLogger("SignalR.Proximity.INotifier"))));

        foreach (var connection in new[] { withCallback, withLogger })
            await connection.Notifier.ToGroups("g", null!).NotifyAsync(t => t.Text("refused"));
        await Eventually.TrueAsync(() => _errors.Count == 1 && own.Errors.Length == 1);
        Assert.Empty(_application.Errors);

        await other.Notifier.ToGroups("g", null!).NotifyAsync(t => t.Text("refused"));
        await Eventually.TrueAsync(() => _application.Errors.Length == 1);
    }

    [Fact]
    public async Task A_callback_that_fails_does_not_stop_the_notifications()
    {
        await using var server = await StartAsync();
        var (connection, receiver) = await ConnectAsync(server);
        await connection.StartAsync(config => config.Notifier.SetLogger(_ => throw new InvalidOperationException("callback")));

        await connection.Notifier.ToGroups("g", null!).NotifyAsync(t => t.Text("refused"));
        await connection.Notifier.ToAll().NotifyAsync(t => t.Text("next"));

        await Eventually.TrueAsync(() => receiver.Received.Length == 1);
    }

    [Fact]
    public async Task An_object_changed_after_the_call_leaves_as_it_was()
    {
        await using var server = await StartAsync();
        var (connection, receiver) = await ConnectAsync(server);

        for (var i = 0; i < 100; i++)
        {
            var text = $"{i}";
            _ = connection.Notifier.ToAll().NotifyAsync(t => t.Text(text));
            text = "changed";
        }

        await Eventually.TrueAsync(() => receiver.Received.Length == 100);
        Assert.DoesNotContain("changed", receiver.Received);
    }

    [Fact]
    public async Task An_asynchronous_action_sends_its_calls_once_it_is_over()
    {
        await using var server = await StartAsync();
        var (connection, receiver) = await ConnectAsync(server);
        var loaded = new TaskCompletionSource<string>();

        var first = connection.Notifier.ToAll().NotifyAsync(async t =>
        {
            t.Text("before");
            t.Text(await loaded.Task);
        });
        await connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("meanwhile"));
        Assert.False(first.IsCompleted);
        loaded.SetResult("loaded");
        await first;
        await connection.Notifier.ToAll().NotifyAndWaitAsync(async t =>
        {
            await Task.Yield();
            t.Text("waited");
        });

        await Eventually.TrueAsync(() => receiver.Received.Length == 4);
        Assert.Equal(["meanwhile", "before", "loaded", "waited"], receiver.Received);
    }

    [Fact]
    public async Task An_asynchronous_action_may_call_from_several_threads()
    {
        await using var server = await StartAsync();
        var (connection, receiver) = await ConnectAsync(server);

        await connection.Notifier.ToAll().NotifyAsync(t => Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(() => t.Text($"{i}")))));

        await Eventually.TrueAsync(() => receiver.Received.Length == 200);
        Assert.Equal(200, receiver.Received.Distinct().Count());
    }

    [Fact]
    public async Task An_error_of_the_action_itself_goes_to_the_caller_and_nothing_is_sent()
    {
        await using var server = await StartAsync();
        var (connection, receiver) = await ConnectAsync(server);
        var caller = connection.Notifier.ToAll();
        void Fail(ITestContract t) { t.Text("no"); throw new FormatException(); }
        async Task FailAsync(ITestContract t) { t.Text("no"); await Task.Yield(); throw new FormatException(); }

        await Assert.ThrowsAsync<FormatException>(async () => await caller.NotifyAsync((Action<ITestContract>)Fail));
        await Assert.ThrowsAsync<FormatException>(() => caller.NotifyAsync(FailAsync));
        await Assert.ThrowsAsync<FormatException>(() => caller.NotifyAndWaitAsync((Action<ITestContract>)Fail));
        await Assert.ThrowsAsync<FormatException>(() => caller.NotifyAndWaitAsync(FailAsync));
        await caller.NotifyAndWaitAsync(t => t.Text("end"));

        await Eventually.TrueAsync(() => receiver.Received.Length > 0);
        Assert.Equal(["end"], receiver.Received);
        Assert.Empty(_application.Errors);
    }

    [Fact]
    public async Task Send_errors_after_an_asynchronous_action_follow_the_same_rules()
    {
        await using var server = await StartAsync();
        var (connection, _) = await ConnectAsync(server);
        var caller = connection.Notifier.ToGroups("g", null!);

        await caller.NotifyAsync(async t => { await Task.Yield(); t.Text("refused"); });
        await Eventually.TrueAsync(() => _application.Errors.Length == 1);
        await Assert.ThrowsAsync<HubException>(() => caller.NotifyAndWaitAsync(async t => { await Task.Yield(); t.Text("refused"); }));

        Assert.Single(_application.Errors);
    }

    [Fact]
    public async Task An_async_void_method_is_refused_instead_of_losing_its_calls()
    {
        await using var server = await StartAsync();
        var (connection, _) = await ConnectAsync(server);
        async void Late(ITestContract t) { await Task.Yield(); t.Text("late"); }

        await Assert.ThrowsAsync<ArgumentException>(async () => await connection.Notifier.ToAll().NotifyAsync(Late));
        await Assert.ThrowsAsync<ArgumentException>(() => connection.Notifier.ToAll().NotifyAndWaitAsync(Late));
    }

    [Fact]
    public async Task Targets_changed_after_the_call_do_not_redirect_the_message()
    {
        await using var server = await StartAsync();
        var sender = await server.ConnectAsync<ITestContract>();
        var (ada, atAda) = (await server.ConnectAsync<ITestContract>("ada"), new TextReceiver());
        var (grace, atGrace) = (await server.ConnectAsync<ITestContract>("grace"), new TextReceiver());
        ada.Client.Attach(atAda);
        grace.Client.Attach(atGrace);

        var target = new string[1];
        for (var i = 0; i < 100; i++)
        {
            target[0] = "ada";
            await sender.Notifier.ToUsers(target).NotifyAsync(t => t.Text("for ada"));
            target[0] = "grace";
            await sender.Notifier.ToUsers(target).NotifyAsync(t => t.Text("for grace"));
        }

        await Eventually.TrueAsync(() => atAda.Received.Length + atGrace.Received.Length == 200);
        Assert.All(atAda.Received, m => Assert.Equal("for ada", m));
        Assert.All(atGrace.Received, m => Assert.Equal("for grace", m));
    }

    [Fact]
    public async Task The_callback_runs_in_the_background_one_error_at_a_time()
    {
        await using var server = await StartAsync();
        var (connection, _) = await ConnectAsync(server);
        using var gate = new ManualResetEventSlim();
        var (running, most) = (0, 0);
        await connection.StartAsync(config => config.Notifier.SetLogger(e =>
        {
            most = Math.Max(most, Interlocked.Increment(ref running));
            gate.Wait(TimeSpan.FromSeconds(20));
            Interlocked.Decrement(ref running);
            _errors.Enqueue(e);
        }));
        var loop = new Everything { Raw = JsonSerializer.SerializeToElement(1) };
        loop.Parent = loop;

        // The caller never runs the callback, and its slowness does not hold up the notifications.
        await Task.Run(() => connection.Notifier.ToAll().NotifyAsync(t => t.All(loop, null))).WaitAsync(TimeSpan.FromSeconds(5));
        await connection.Notifier.ToGroups("g", null!).NotifyAsync(t => t.Text("refused"));
        await connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("next")).WaitAsync(TimeSpan.FromSeconds(5));
        gate.Set();

        await Eventually.TrueAsync(() => _errors.Count == 2);
        Assert.Equal(1, most);
    }

    [Fact]
    public async Task A_send_belongs_to_the_trace_of_its_caller()
    {
        var started = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "Microsoft.AspNetCore.SignalR.Client",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = started.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);
        await using var server = await StartAsync();
        var (connection, _) = await ConnectAsync(server);
        await connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("before"));

        using var request = new Activity("request").Start();
        await connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("1"));
        await connection.Notifier.ToAll().NotifyAsync(t => t.Text("2"));

        await Eventually.TrueAsync(() => started.Count(a => a.TraceId == request.TraceId) == 2);
    }

    private sealed class Logs : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<(Exception?, string)> _errors = new();
        public (Exception? Error, string Message)[] Errors => [.. _errors];

        public ILogger CreateLogger(string categoryName) =>
            categoryName == "SignalR.Proximity.INotifier" ? this : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error) _errors.Enqueue((exception, formatter(state, exception)));
        }
        public void Dispose() { }
    }
}

public class LocalNotifyTests() : NotifyTests(HubLocation.Local)
{
    [Fact]
    public async Task A_service_that_stops_with_the_host_still_sends_what_is_left()
    {
        var receiver = new TextReceiver();
        var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(), s => s.AddHostedService<Farewell>(), HubLocation.Local);
        (await server.ConnectAsync<ITestContract>()).Client.Attach(receiver);

        // As with Ctrl+C: the application says that it stops, then stops its services.
        server.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
        await server.Services.GetRequiredService<IHost>().StopAsync();

        // Everything has left. The receiver may still be reading.
        await Eventually.TrueAsync(() => receiver.Received.Length == 200);
        Assert.Equal(Enumerable.Range(0, 200).Select(i => $"{i}"), receiver.Received);
        await server.DisposeAsync();
    }

    private sealed class Farewell(IServiceProvider services) : IHostedService
    {
        private IConnection<ITestContract> _connection = null!;

        public Task StartAsync(CancellationToken cancellationToken)
        {
            _connection = services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>();
            services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.Register(() => _connection.StartAsync().Wait());
            return Task.CompletedTask;
        }

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            for (var i = 0; i < 200; i++)
                await _connection.Notifier.ToAll().NotifyAsync(t => t.Text($"{i}"));
            await _connection.StopAsync(cancellationToken);
        }
    }
}

public class RemoteNotifyTests() : NotifyTests(HubLocation.Remote)
{
    [Fact]
    public async Task The_caller_does_not_wait_and_the_queue_is_bounded()
    {
        // The server does not answer until the gate opens: whatever is sent stays in the queue.
        var (entered, gate) = (new TaskCompletionSource(), new TaskCompletionSource<bool>());
        await using var server = await StartGatedAsync(entered, gate);
        var (errors, receiver) = (new ConcurrentQueue<Exception>(), new TextReceiver());
        (await server.ConnectAsync<ITestContract>()).Client.Attach(receiver);
        var connection = await server.ConnectAsync<ITestContract>();
        await connection.StartAsync(config => config.Notifier.SetLogger(errors.Enqueue));
        var join = connection.Client.JoinGroupsAsync("g");
        await entered.Task;

        for (var i = 0; i < 10_001; i++)
            Assert.True(connection.Notifier.ToOthers().NotifyAsync(t => t.Text("x")).IsCompletedSuccessfully);

        await Eventually.TrueAsync(() => errors.Count == 1);
        Assert.Contains("10000", Assert.Single(errors).Message);
        Assert.False(join.IsCompleted);
        gate.SetResult(true);
        await join;
        await connection.StopAsync();
        await Eventually.TrueAsync(() => receiver.Received.Length == 10_000);
    }

    [Fact]
    public async Task A_stop_that_is_cancelled_closes_and_reports_what_is_left()
    {
        var (entered, gate) = (new TaskCompletionSource(), new TaskCompletionSource<bool>());
        await using var server = await StartGatedAsync(entered, gate);
        var errors = new ConcurrentQueue<Exception>();
        var connection = await server.ConnectAsync<ITestContract>();
        await connection.StartAsync(config => config.Notifier.SetLogger(errors.Enqueue));
        var join = connection.Client.JoinGroupsAsync("g");
        await entered.Task;
        _ = connection.Notifier.ToAll().NotifyAsync(t => t.Text("left"));

        using var limit = new CancellationTokenSource(200);
        await connection.StopAsync(limit.Token);

        Assert.Null(connection.ConnectionId);
        await Assert.ThrowsAnyAsync<Exception>(() => join);
        await Eventually.TrueAsync(() => errors.Count == 1);
        gate.SetResult(true);
    }

    [Fact]
    public async Task A_stop_waits_as_long_as_what_is_left_makes_progress()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.UseGroupPolicy(async _ =>
        {
            await Task.Delay(1000);
            return true;
        })));
        var connection = await server.ConnectAsync<ITestContract>();
        var joins = Enumerable.Range(0, 7).Select(i => connection.Client.JoinGroupsAsync($"{i}")).ToArray();

        await connection.StopAsync();

        await Task.WhenAll(joins);
    }

    [Fact]
    public async Task A_stop_does_not_wait_forever_for_a_hub_that_does_not_answer()
    {
        var (entered, gate) = (new TaskCompletionSource(), new TaskCompletionSource<bool>());
        await using var server = await StartGatedAsync(entered, gate);
        var connection = await server.ConnectAsync<ITestContract>();
        var join = connection.Client.JoinGroupsAsync("g");
        await entered.Task;

        try
        {
            await connection.StopAsync().WaitAsync(TimeSpan.FromSeconds(15));
            await Assert.ThrowsAnyAsync<Exception>(() => join);
        }
        finally
        {
            gate.TrySetResult(true);
        }
    }

    private static Task<TestServer> StartGatedAsync(TaskCompletionSource entered, TaskCompletionSource<bool> gate) =>
        TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.UseGroupPolicy(async _ =>
        {
            entered.TrySetResult();
            return await gate.Task;
        })));
}
