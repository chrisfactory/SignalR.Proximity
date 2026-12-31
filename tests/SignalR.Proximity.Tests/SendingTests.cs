using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>What sending costs, and what the logs tell. See also <see cref="NotifyTests"/>.</summary>
public class SendingTests
{
    /// <summary>A server that runs several calls of a client at once, to see which ones left without waiting for an answer.</summary>
    private sealed class Gate : IHubFilter
    {
        private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ConcurrentQueue<string> _entered = new();

        /// <summary>"Notify" or "Join", in the order they came.</summary>
        public string[] Entered => [.. _entered];
        public void Open() => _open.SetResult();

        public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext context, Func<HubInvocationContext, ValueTask<object?>> next)
        {
            var scope = ((ProximityHubRequest)context.HubMethodArguments[0]!).Scope!;
            // What a client asks when it starts, without any group.
            if (scope.Request == "Client.Quit.Groups") return await next(context);
            _entered.Enqueue(scope.Request!.StartsWith("Notify") ? "Notify" : "Join");
            await _open.Task;
            return await next(context);
        }
    }

    private static Task<TestServer> StartAsync(Gate gate) => TestServer.StartAsync(e => e.MapProximity<ITestContract>(), s => s.AddSignalR(o =>
    {
        o.MaximumParallelInvocationsPerClient = 200;
        o.AddFilter(gate);
    }));

    [Fact]
    public async Task A_message_does_not_wait_for_the_answer_to_the_previous_one()
    {
        var gate = new Gate();
        await using var server = await StartAsync(gate);
        var connection = await server.ConnectAsync<ITestContract>();

        await connection.Notifier.ToAll().NotifyAsync(t => { t.Text("1"); t.Text("2"); });
        for (var i = 0; i < 150; i++)
            await connection.Notifier.ToAll().NotifyAsync(t => t.Text("x"));

        // The first action has two messages.
        await Eventually.TrueAsync(() => gate.Entered.Length == 101);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(101, gate.Entered.Length);
        gate.Open();
        await Eventually.TrueAsync(() => gate.Entered.Length == 152);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_group_is_joined_after_what_was_sent_before_and_before_the_rest(bool byPage)
    {
        var gate = new Gate();
        await using var server = await StartAsync(gate);
        await using var node = byPage ? await NodeClient.StartAsync(server.Url) : null;
        Task sent;
        if (node != null)
            sent = node.GetAsync("sendThenJoin", "g");
        else
        {
            var connection = await server.ConnectAsync<ITestContract>();
            var all = connection.Notifier.ToAll();
            sent = Task.WhenAll(all.NotifyAndWaitAsync(t => t.Text("1")), all.NotifyAndWaitAsync(t => t.Text("2")),
                connection.Client.JoinGroupsAsync("g"), all.NotifyAndWaitAsync(t => t.Text("3")));
        }

        await Eventually.TrueAsync(() => gate.Entered.Length == 2);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(["Notify", "Notify"], gate.Entered);
        gate.Open();
        await sent;
        Assert.Equal(["Notify", "Notify", "Join", "Notify"], gate.Entered);
    }

    [Fact]
    public async Task A_large_message_does_not_cut_a_local_connection()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(), location: HubLocation.Local);
        var connection = await server.ConnectAsync<ITestContract>();
        var receiver = new TextReceiver();
        connection.Client.Attach(receiver);
        var id = connection.ConnectionId;
        var large = new string('x', 1_000_000);

        await connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text(large));

        await Eventually.TrueAsync(() => receiver.Received.Length == 1);
        Assert.Equal(large, receiver.Received[0]);
        Assert.Equal(id, connection.ConnectionId);
    }

    [Theory]
    [InlineData(HubLocation.Local)]
    [InlineData(HubLocation.Remote)]
    public async Task A_connection_that_has_just_started_misses_nothing(HubLocation location)
    {
        // The hub takes its time to be able to reach each connection.
        var busy = new BusyHub { Delay = TimeSpan.FromMilliseconds(100) };
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(), busy.AddTo, location);
        var sender = await server.ConnectAsync<ITestContract>();
        var ada = await server.ConnectAsync<ITestContract>("ada");
        var receiver = new TextReceiver();
        ada.Client.Attach(receiver);

        await sender.Notifier.ToUsers("ada").NotifyAndWaitAsync(t => t.Text("first"));

        await Eventually.TrueAsync(() => receiver.Received.Length == 1);
    }

    [Fact]
    public async Task The_other_options_of_the_hub_still_apply_to_local_connections()
    {
        var gate = new Gate();
        gate.Open();
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(), s => s.AddSignalR(o => o.AddFilter(gate)), HubLocation.Local);

        await (await server.ConnectAsync<ITestContract>()).Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("x"));

        Assert.Equal(["Notify"], gate.Entered);
    }

    [Theory]
    [InlineData(HubLocation.Local)]
    [InlineData(HubLocation.Remote)]
    public async Task A_connection_that_only_sends_writes_nothing_in_the_logs(HubLocation location)
    {
        var logs = new AllLogs();
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(), location: location, logs: logs);
        var connection = await server.ConnectAsync<ITestContract>();
        var other = new TextReceiver();
        (await server.ConnectAsync<ITestContract>()).Client.Attach(other);

        await connection.Notifier.ToAll().NotifyAndWaitAsync(t => { t.Text("x"); t.Over("y", 1); });

        await Eventually.TrueAsync(() => other.Received.Length == 2);
        await Task.Delay(Eventually.Quiet);
        Assert.Empty(logs.Problems);
    }

    [Fact]
    public async Task A_page_that_only_sends_writes_nothing_in_the_console()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        await using var node = await NodeClient.StartAsync(server.Url);
        await node.GetAsync("detach");
        var before = node.Errors;

        await node.GetAsync("send", "Text", "x");

        await Task.Delay(Eventually.Quiet);
        Assert.Equal(before, node.Errors);
        Assert.Empty(node.Received);
    }

    [Theory]
    [InlineData(HubLocation.Local)]
    [InlineData(HubLocation.Remote)]
    public async Task The_error_of_a_receiver_is_logged_and_the_others_receive(HubLocation location)
    {
        var logs = new AllLogs();
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(), location: location, logs: logs);
        var connection = await server.ConnectAsync<ITestContract>();
        var receiver = new TextReceiver();
        connection.Client.Attach(new TextReceiver(_ => throw new FormatException("careless")));
        connection.Client.Attach(receiver);

        await connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("x"));

        await Eventually.TrueAsync(() => receiver.Received.Length == 1 && !logs.Problems.IsEmpty);
        Assert.Contains("A receiver of Proximity.Tests.Contracts.ITestContract failed on Text.", Assert.Single(logs.Problems));
    }

    [Fact]
    public async Task The_error_of_a_receiver_of_a_page_is_logged()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        await using var node = await NodeClient.StartAsync(server.Url, logger: "function");

        await node.GetAsync("send", "Text", "careless");
        await node.GetAsync("send", "Text", "next");

        await Eventually.TrueAsync(() => node.Received.Length == 2);
        await Eventually.TrueAsync(() => node.Named("logged").Any(e => e.GetProperty("message").GetString()!.Contains("failed on Text")));
    }

    [Fact]
    public async Task A_start_that_gives_up_tells_why()
    {
        var logs = new AllLogs();
        await using var server = await TestServer.StartAsync(_ => { }, logs: logs);
        var connection = server.Connect<ITestContract>(null, b => b.UseUrlBase(KeepConnectedTests.FreeAddress()));

        Assert.False(await connection.StartAsync());

        await Eventually.TrueAsync(() => !logs.Problems.IsEmpty);
        Assert.Contains("The connection of Proximity.Tests.Contracts.ITestContract could not start.", Assert.Single(logs.Problems));
    }

    /// <summary>Refused, then out of reach: an answer, then none.</summary>
    private sealed class RefusesThenLeaves : HttpMessageHandler
    {
        private readonly HttpResponseMessage _refusal = new(HttpStatusCode.Forbidden);
        private int _asked;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Interlocked.Increment(ref _asked) == 1 ? Task.FromResult(_refusal) : throw new HttpRequestException("out of reach");

        protected override void Dispose(bool disposing)
        {
            if (disposing) _refusal.Dispose();
            base.Dispose(disposing);
        }
    }

    [Fact]
    public async Task A_start_that_was_refused_then_finds_nobody_tells_both()
    {
        var logs = new AllLogs();
        await using var server = await TestServer.StartAsync(_ => { }, logs: logs);
        var handler = new RefusesThenLeaves();
        var connection = server.Connect<ITestContract>(null, b => b.UseRetryPolicy([TimeSpan.Zero, TimeSpan.Zero])
            .ConfigureHttpConnection(o => o.HttpMessageHandlerFactory = _ => handler));
        var refusals = new ConcurrentQueue<ConnectionRefusal>();
        connection.OnRefused(refusals.Enqueue);

        Assert.False(await connection.StartAsync());

        await Eventually.TrueAsync(() => !refusals.IsEmpty && !logs.Problems.IsEmpty);
        Assert.Equal(HttpStatusCode.Forbidden, Assert.Single(refusals).StatusCode);
        Assert.Contains("could not start.", Assert.Single(logs.Problems));
    }

    /// <summary>Refuses the texts that begin with "bad", and says which.</summary>
    private sealed class RefusesBadTexts : IHubFilter
    {
        public ValueTask<object?> InvokeMethodAsync(HubInvocationContext context, Func<HubInvocationContext, ValueTask<object?>> next)
        {
            var text = $"{(context.HubMethodArguments.ElementAtOrDefault(1) as object[])?.FirstOrDefault()}";
            return text.StartsWith("bad") ? throw new HubException(text) : next(context);
        }
    }

    [Fact]
    public async Task Every_error_of_an_action_is_told_and_its_other_calls_are_sent()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(), s => s.AddSignalR(o => o.AddFilter(new RefusesBadTexts())));
        var connection = await server.ConnectAsync<ITestContract>();
        var errors = new ConcurrentQueue<Exception>();
        await connection.StartAsync(config => config.Notifier.SetLogger(errors.Enqueue));
        var receiver = new TextReceiver();
        connection.Client.Attach(receiver);

        await connection.Notifier.ToAll().NotifyAsync(t => { t.Text("bad 1"); t.Text("good"); t.Text("bad 2"); });

        await Eventually.TrueAsync(() => errors.Count == 2 && receiver.Received.Length == 1);
        Assert.All(errors.Zip(["bad 1", "bad 2"]), e => Assert.Contains(e.Second, e.First.Message));
        Assert.Equal(["good"], receiver.Received);
        await Assert.ThrowsAsync<HubException>(() => connection.Notifier.ToAll().NotifyAndWaitAsync(t => { t.Text("bad 3"); t.Text("bad 4"); }));
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(2, errors.Count);
    }

    [Fact]
    public async Task A_page_whose_queue_is_full_still_joins_its_groups_again()
    {
        var dist = new Uri(Path.Combine(Repository.PathOf("InteropDirectory"), "../../src/SignalR.Proximity.TS/dist/"));
        using var node = Process.Start(new ProcessStartInfo("node", ["--input-type=module", "-e", $$"""
            import { SendQueue } from "{{dist}}queue.js";
            import { JoinedGroups } from "{{dist}}groups.js";
            const queue = new SendQueue(), asked = [];
            const groups = new JoinedGroups({ queue, contract: "c", report() { }, connection: { state: "Connected" },
                interact: async scope => { asked.push(scope.Arguments[0]); }, enqueueAlone: item => queue.sendAlone(item) });
            await groups.join(["g"]);
            let open; const gate = new Promise(resolve => open = resolve);
            for (let i = 0; i < SendQueue.capacity; i++) queue.send(() => gate);
            const refused = await queue.send(() => gate).then(() => "sent", () => "refused");
            const joined = groups.joinAgain();
            open();
            await joined;
            console.log(refused, asked.join());
            """]) { RedirectStandardOutput = true, RedirectStandardError = true })!;

        var output = await node.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal("refused g,g", output.Trim());
    }

    [Fact]
    public async Task A_hub_can_add_its_own_rule_to_what_it_receives()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<PoliteHub, ITestContract>());
        var connection = await server.ConnectAsync<ITestContract>();
        var receiver = new TextReceiver();
        connection.Client.Attach(receiver);

        await connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.TwoTexts("a", "b"));
        await Assert.ThrowsAsync<HubException>(() => connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("rude")));

        await Eventually.TrueAsync(() => receiver.Received.Length > 0);
        Assert.Equal(["a|b"], receiver.Received);
    }

    public class PoliteHub : ProximityHub<ITestContract>
    {
        public override Task Interact(ProximityHubRequest request, object[] args) =>
            request.Argument?.Contains("Void Text(") == true ? throw new HubException("rude") : base.Interact(request, args);
    }

    internal sealed class AllLogs : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Problems { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning) Problems.Enqueue(formatter(state, exception));
        }
        public void Dispose() { }
    }
}
