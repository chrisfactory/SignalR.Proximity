using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>A state that changes often: few messages, and the last one always arrives.</summary>
public class AtMostEveryTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan Endless = TimeSpan.FromHours(1);

    /// <summary>What reaches the server, in its order. It can hold the calls back, refuse them, and cut the clients.</summary>
    private sealed class Watch : IHubFilter
    {
        private readonly ConcurrentQueue<(string Text, TimeSpan At)> _calls = new();
        private readonly ConcurrentDictionary<string, HubCallerContext> _clients = new();
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public volatile TaskCompletionSource? Hold;
        public volatile bool Refuses;

        /// <summary>Until then, SignalR is connected but the clients are not ready.</summary>
        public volatile TaskCompletionSource? Ready;
        public volatile int Asked;

        /// <summary>The first argument of each call, with its targets when there are some.</summary>
        public string[] Texts => [.. _calls.Select(c => c.Text)];

        public TimeSpan[] Times => [.. _calls.Select(c => c.At)];

        public void Cut()
        {
            foreach (var client in _clients.Values) client.GetHttpContext()!.Abort();
        }

        public Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
        {
            _clients[context.Context.ConnectionId] = context.Context;
            return next(context);
        }

        public Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
        {
            _clients.TryRemove(context.Context.ConnectionId, out _);
            return next(context, exception);
        }

        public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext context, Func<HubInvocationContext, ValueTask<object?>> next)
        {
            var request = (ProximityHubRequest)context.HubMethodArguments[0]!;
            if (request.Scope!.Request!.StartsWith("Client."))
            {
                Asked++;
                if (Ready is { } ready) await ready.Task;
                return await next(context);
            }
            if (Refuses) throw new HubException("refused");
            var targets = string.Concat((request.Scope.Arguments ?? []).Prepend(request.Scope.Argument).Where(a => a != null).Select(a => a + ":"));
            _calls.Enqueue((targets + ((object[])context.HubMethodArguments[1]!)[0], _clock.Elapsed));
            if (Hold is { } hold) await hold.Task;
            return await next(context);
        }
    }

    private readonly Watch _watch = new();
    private readonly ConcurrentQueue<Exception> _errors = new();

    private Task<TestServer> StartServerAsync(HubLocation location = HubLocation.Remote) =>
        TestServer.StartAsync(e => e.MapProximity<ITestContract>(), s => s.AddSignalR(o => o.AddFilter(_watch)), location);

    private async Task<IConnection<ITestContract>> ConnectAsync(TestServer server)
    {
        var connection = server.Connect<ITestContract>("ada", b => b.KeepConnected(TimeSpan.FromMilliseconds(100)));
        Assert.True(await connection.StartAsync(c => c.Notifier.SetLogger(_errors.Enqueue)));
        return connection;
    }

    private Task ReachedAsync(params string[] texts) =>
        Eventually.TrueAsync(() => _watch.Texts.SequenceEqual(texts), () => $"Expected {string.Join(' ', texts)}, got {string.Join(' ', _watch.Texts)}. {string.Join(' ', _errors)}");

    [Theory]
    [InlineData(HubLocation.Remote)]
    [InlineData(HubLocation.Local)]
    public async Task A_burst_costs_few_messages_and_its_last_one_arrives(HubLocation location)
    {
        await using var server = await StartServerAsync(location);
        var ada = await ConnectAsync(server);
        var clock = Stopwatch.StartNew();
        for (var i = 1; i <= 500; i++)
        {
            await ada.Notifier.ToAll().AtMostEvery(Short).NotifyAsync(t => t.Text($"{i}"));
            if (i % 10 == 0) await Task.Delay(10);
        }
        var windows = clock.Elapsed / Short;

        await Eventually.TrueAsync(() => _watch.Texts.LastOrDefault() == "500");
        await Task.Delay(Short * 2);
        Assert.Equal("1", _watch.Texts[0]);
        Assert.Equal("500", _watch.Texts[^1]);
        Assert.InRange(_watch.Texts.Length, 2, (int)windows + 2);
        Assert.Equal(_watch.Texts.Select(int.Parse).Order(), _watch.Texts.Select(int.Parse));
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task There_is_a_delay_between_two_messages_and_none_after_a_rest()
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        var all = ada.Notifier.ToAll().AtMostEvery(Short);

        await all.NotifyAsync(t => t.Text("1"));
        await all.NotifyAsync(t => t.Text("2"));
        await ReachedAsync("1", "2");
        Assert.InRange(_watch.Times[1] - _watch.Times[0], Short * 0.8, Short * 5);

        await Task.Delay(Short * 2);
        var clock = Stopwatch.StartNew();
        await all.NotifyAsync(t => t.Text("3"));
        await ReachedAsync("1", "2", "3");
        Assert.True(clock.Elapsed < Short, $"It waited {clock.Elapsed}.");
    }

    [Fact]
    public async Task Other_targets_methods_and_keys_do_not_replace_each_other()
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        for (var i = 1; i <= 3; i++)
        {
            await ada.Notifier.ToUsers("ada").AtMostEvery(Endless).NotifyAsync(t => t.Text($"{i}"));
            await ada.Notifier.ToUsers("bob").AtMostEvery(Endless).NotifyAsync(t => t.Text($"{i}"));
            await ada.Notifier.ToGroups("bob").AtMostEvery(Endless).NotifyAsync(t => t.Text($"g{i}"));
            await ada.Notifier.ToUsers("ada").AtMostEvery(Endless).NotifyAsync(t => t.TwoTexts($"two{i}", ""));
            await ada.Notifier.ToUsers("ada").AtMostEvery(Endless, "a.zip").NotifyAsync(t => t.Text($"a{i}"));
            await ada.Notifier.ToUsers("ada").AtMostEvery(Endless, "b.zip").NotifyAsync(t => t.Text($"b{i}"));
        }
        await ada.StopAsync();

        string[] Each(int i) => [$"ada:{i}", $"bob:{i}", $"bob:g{i}", $"ada:two{i}", $"ada:a{i}", $"ada:b{i}"];
        Assert.Equal(Each(1), _watch.Texts[..6]);
        Assert.Equal(Each(3).Order(), _watch.Texts[6..].Order());
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task The_same_targets_are_recognized_in_any_order()
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);

        await ada.Notifier.ToUsers("ada", "bob").AtMostEvery(Endless).NotifyAsync(t => t.Text("1"));
        await ada.Notifier.ToUsers("bob", "ada").AtMostEvery(Endless).NotifyAsync(t => t.Text("2"));
        await ada.Notifier.ToUsers("ada", "bob", "ada").AtMostEvery(Endless).NotifyAsync(t => t.Text("3"));
        await ada.StopAsync();

        await ReachedAsync("ada:bob:1", "ada:bob:ada:3");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_ordinary_message_does_not_overtake_what_waits(bool wait)
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        await ada.Notifier.ToUsers("ada").AtMostEvery(Endless).NotifyAsync(t => t.Text("1"));
        await ada.Notifier.ToUsers("ada").AtMostEvery(Endless).NotifyAsync(t => t.Text("99"));
        await ada.Notifier.ToUsers("bob").AtMostEvery(Endless).NotifyAsync(t => t.Text("1"));
        await ada.Notifier.ToUsers("bob").AtMostEvery(Endless).NotifyAsync(t => t.Text("99"));

        var user = ada.Notifier.ToUsers("ada");
        await (wait ? user.NotifyAndWaitAsync(t => t.Text("finished")) : user.NotifyAsync(t => t.Text("finished")));

        await ReachedAsync("ada:1", "bob:1", "ada:99", "ada:finished");
        await ada.StopAsync();
        await ReachedAsync("ada:1", "bob:1", "ada:99", "ada:finished", "bob:99");
    }

    [Fact]
    public async Task What_changes_after_the_call_does_not_leave()
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        var list = new List<string> { "first" };
        await ada.Notifier.ToAll().AtMostEvery(Endless).NotifyAsync(t => t.Lists([], [], null));
        await ada.Notifier.ToAll().AtMostEvery(Endless).NotifyAsync(t => t.Lists(list, [], null));
        list.Add("later");
        await ada.StopAsync();

        Assert.Equal(["first"], JsonSerializer.Deserialize<string[]>(_watch.Texts[1])!);
    }

    [Fact]
    public async Task What_waits_during_a_cut_arrives_once_the_connection_is_back()
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        var states = new ConcurrentQueue<HubConnectionState>();
        var cut = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ada.OnStateChanged(s => { states.Enqueue(s); if (s == HubConnectionState.Reconnecting) cut.TrySetResult(); });
        var all = ada.Notifier.ToAll().AtMostEvery(TimeSpan.FromMilliseconds(20));

        await all.NotifyAsync(t => t.Text("1"));
        await ReachedAsync("1");
        _watch.Cut();
        await cut.Task.WaitAsync(TimeSpan.FromSeconds(10));
        for (var i = 2; i <= 50; i++) await all.NotifyAsync(t => t.Text($"{i}"));

        await Eventually.TrueAsync(() => _watch.Texts[^1] == "50", () => string.Join(' ', _watch.Texts) + string.Join(' ', _errors));
        Assert.Equal(HubConnectionState.Connected, states.Last());
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task What_was_under_way_during_a_cut_leaves_again()
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        var hold = _watch.Hold = new TaskCompletionSource();
        await ada.Notifier.ToAll().AtMostEvery(Short).NotifyAsync(t => t.Text("100 %"));
        await ReachedAsync("100 %");

        _watch.Cut();
        _watch.Hold = null;
        hold.SetException(new IOException("cut"));

        await ReachedAsync("100 %", "100 %");
        await Task.Delay(TimeSpan.FromSeconds(2));
        await ReachedAsync("100 %", "100 %");
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task What_was_under_way_does_not_replace_a_newer_one()
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        var hold = _watch.Hold = new TaskCompletionSource();
        var all = ada.Notifier.ToAll().AtMostEvery(Short);
        await all.NotifyAsync(t => t.Text("1"));
        await ReachedAsync("1");
        await all.NotifyAsync(t => t.Text("2"));

        _watch.Cut();
        _watch.Hold = null;
        hold.SetException(new IOException("cut"));

        await ReachedAsync("1", "2");
        await Task.Delay(TimeSpan.FromSeconds(2));
        await ReachedAsync("1", "2");
    }

    /// <summary>Cuts at any moment: whatever happens, the page never stays at 99 %.</summary>
    [Fact]
    public async Task The_last_one_arrives_whenever_the_cuts_happen()
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        var seed = Environment.TickCount;
        var random = new Random(seed);
        for (var round = 0; round < 15; round++)
        {
            var last = $"{round}/100";
            var delay = TimeSpan.FromMilliseconds(random.Next(1, 40));
            for (var i = 0; i <= 100; i++)
            {
                await ada.Notifier.ToAll().AtMostEvery(delay).NotifyAsync(t => t.Text($"{round}/{i}"));
                if (random.Next(40) == 0) _watch.Cut();
                if (random.Next(10) == 0) await Task.Delay(random.Next(20));
            }
            if (random.Next(2) == 0) _watch.Cut();
            await Eventually.TrueAsync(() => _watch.Texts.LastOrDefault() == last, () => $"Seed {seed}, round {round}: {_watch.Texts.LastOrDefault()}. {string.Join(' ', _errors)}");
        }
        // A cut may come while the connection comes back, which is told: no message is lost.
        Assert.DoesNotContain(_errors, e => !e.Message.Contains("could not be opened by its hub"));
    }

    [Fact]
    public async Task Stopping_sends_what_waits_and_the_connection_can_start_again()
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        var all = ada.Notifier.ToAll().AtMostEvery(Endless);
        await all.NotifyAsync(t => t.Text("1"));
        await all.NotifyAsync(t => t.Text("2"));
        await ada.StopAsync();
        await ReachedAsync("1", "2");

        await all.NotifyAsync(t => t.Text("stopped"));
        await Eventually.TrueAsync(() => _errors.Count == 1);

        Assert.True(await ada.StartAsync());
        await all.NotifyAsync(t => t.Text("3"));
        await ada.StopAsync();
        await ReachedAsync("1", "2", "3");
        Assert.Single(_errors);
    }

    [Fact]
    public async Task A_slow_server_receives_the_latest_rather_than_all()
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        var hold = _watch.Hold = new TaskCompletionSource();
        var all = ada.Notifier.ToAll().AtMostEvery(TimeSpan.FromMilliseconds(10));
        for (var i = 1; i <= 30; i++)
        {
            await all.NotifyAsync(t => t.Text($"{i}"));
            await Task.Delay(10);
        }
        _watch.Hold = null;
        hold.SetResult();

        await ReachedAsync("1", "30");
    }

    [Fact]
    public async Task A_refusal_goes_to_the_logger_and_is_not_repeated()
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        _watch.Refuses = true;
        await ada.Notifier.ToAll().AtMostEvery(TimeSpan.FromMilliseconds(10)).NotifyAsync(t => t.Text("1"));

        await Eventually.TrueAsync(() => _errors.Count == 1);
        Assert.Contains("refused", _errors.Single().Message);
        _watch.Refuses = false;
        await Task.Delay(1500);
        Assert.Empty(_watch.Texts);
        Assert.Single(_errors);
    }

    [Fact]
    public async Task Waiting_for_the_answer_is_refused()
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        var all = ada.Notifier.ToAll().AtMostEvery(Short);

        Assert.Contains("AtMostEvery", (await Assert.ThrowsAsync<NotSupportedException>(() => all.NotifyAndWaitAsync(t => t.Text("1")))).Message);
        await Assert.ThrowsAsync<NotSupportedException>(() => all.NotifyAndWaitAsync(async t => { await Task.Yield(); t.Text("1"); }));
        foreach (var delay in new[] { TimeSpan.Zero, -Short, TimeSpan.MaxValue })
            Assert.Throws<ArgumentOutOfRangeException>(() => ada.Notifier.ToAll().AtMostEvery(delay));
    }

    [Fact]
    public async Task A_page_sends_few_messages_and_the_last_one()
    {
        await using var server = await StartServerAsync();
        await using var page = await NodeClient.StartAsync(server.Url, keepConnected: true);
        await page.GetAsync("started");

        var clock = Stopwatch.StartNew();
        await page.GetAsync("progress", 300, 500, "");
        var windows = clock.Elapsed / Short;
        await Eventually.TrueAsync(() => _watch.Texts.LastOrDefault() == "500", () => string.Join(' ', _watch.Texts));
        await Task.Delay(Short * 2);
        Assert.InRange(_watch.Texts.Length, 2, (int)windows + 2);
        Assert.Equal(["1", "500"], new[] { _watch.Texts[0], _watch.Texts[^1] });
    }

    [Fact]
    public async Task A_page_keeps_targets_methods_and_keys_apart_and_sends_them_when_it_stops()
    {
        const int Hour = 3_600_000;
        await using var server = await StartServerAsync();
        await using var page = await NodeClient.StartAsync(server.Url, keepConnected: true, logger: "function");
        await page.GetAsync("started");
        for (var i = 1; i <= 3; i++)
        {
            await page.GetAsync("latest", Hour, null, "ada", "Text", $"{i}");
            await page.GetAsync("latest", Hour, null, "bob", "Text", $"{i}");
            await page.GetAsync("latest", Hour, null, "ada", "TwoTexts", $"two{i}", "");
            await page.GetAsync("latest", Hour, "a.zip", "ada", "Text", $"a{i}");
        }
        await ReachedAsync("ada:1", "bob:1", "ada:two1", "ada:a1");

        // An ordinary message, for ada only.
        await page.GetAsync("sendTo", "toUsers", new[] { "ada" }, "Text", "finished");
        await ReachedAsync("ada:1", "bob:1", "ada:two1", "ada:a1", "ada:3", "ada:two3", "ada:a3", "ada:finished");
        await page.GetAsync("stop");
        await ReachedAsync("ada:1", "bob:1", "ada:two1", "ada:a1", "ada:3", "ada:two3", "ada:a3", "ada:finished", "bob:3");

        // Stopped: the error is told at once.
        await page.GetAsync("latest", Hour, null, "ada", "Text", "stopped");
        await Eventually.TrueAsync(() => page.Named("logged").Any(e => e.ToString().Contains("could not be sent")));
        await page.GetAsync("start");
        await page.GetAsync("latest", Hour, null, "ada", "Text", "again");
        await Eventually.TrueAsync(() => _watch.Texts[^1] == "ada:again");
    }

    [Fact]
    public async Task The_last_one_of_a_page_arrives_whenever_the_cuts_happen()
    {
        await using var server = await StartServerAsync();
        await using var page = await NodeClient.StartAsync(server.Url, keepConnected: true, logger: "function");
        await page.GetAsync("started");
        var seed = Environment.TickCount;
        var random = new Random(seed);
        for (var round = 0; round < 12; round++)
        {
            var sending = page.GetAsync("progress", random.Next(1, 40), 100, $"{round}/");
            for (var cut = random.Next(4); cut > 0; cut--)
            {
                await Task.Delay(random.Next(60));
                _watch.Cut();
            }
            await sending;
            if (random.Next(2) == 0) _watch.Cut();
            await Eventually.TrueAsync(() => _watch.Texts.LastOrDefault() == $"{round}/100", () => $"Seed {seed}, round {round}: {_watch.Texts.LastOrDefault()}. {string.Join(' ', page.Named("logged"))}");
        }
        Assert.DoesNotContain(page.Named("logged"), e => e.ToString().Contains("could not be sent"));
    }

    [Fact]
    public async Task What_was_under_way_from_a_page_during_a_cut_leaves_again_and_a_refusal_does_not()
    {
        await using var server = await StartServerAsync();
        await using var page = await NodeClient.StartAsync(server.Url, keepConnected: true, logger: "function");
        await page.GetAsync("started");
        var hold = _watch.Hold = new TaskCompletionSource();
        await page.GetAsync("latest", 300, null, "ada", "Text", "100 %");
        await ReachedAsync("ada:100 %");
        _watch.Cut();
        _watch.Hold = null;
        hold.SetException(new IOException("cut"));
        await ReachedAsync("ada:100 %", "ada:100 %");

        _watch.Refuses = true;
        await page.GetAsync("latest", 10, null, "bob", "Text", "1");
        await Eventually.TrueAsync(() => page.Named("logged").Count(e => e.ToString().Contains("refused")) == 1);
        await Task.Delay(500);
        Assert.Single(page.Named("logged"), e => e.ToString().Contains("could not be sent"));
    }

    [Fact]
    public async Task A_page_gives_a_valid_delay_and_its_objects_are_read_at_the_call()
    {
        await using var server = await StartServerAsync();
        await using var page = await NodeClient.StartAsync(server.Url);
        foreach (var delay in new[] { 0L, -1L, 2147483648L })
            Assert.Contains("atMostEvery", (await page.RunAsync("latestOf", delay)).GetProperty("error").GetString());
        await page.GetAsync("latestThenChange");
        await page.GetAsync("stop");
        Assert.Equal(2, _watch.Texts.Length);
        Assert.DoesNotContain("changed", _watch.Texts[1]);
    }

    /// <summary>A refusal of each progress is told, even while newer ones replace it.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 200)] // the refusal comes before the next call
    [InlineData(true, 200)]
    public async Task Refusals_are_told_while_calls_go_on(bool fromPage, int spacing)
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        await using var page = await NodeClient.StartAsync(server.Url, keepConnected: true, logger: "function");
        await page.GetAsync("started");
        _watch.Refuses = true;
        bool IsTold() => fromPage ? page.Named("logged").Any(e => e.ToString().Contains("refused")) : !_errors.IsEmpty;

        var clock = Stopwatch.StartNew();
        for (var i = 0; !IsTold(); i++)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), "Nothing is told while the calls go on.");
            if (fromPage) await page.GetAsync("latest", 5, null, "ada", "Text", $"{i}");
            else await ada.Notifier.ToAll().AtMostEvery(TimeSpan.FromMilliseconds(5)).NotifyAsync(t => t.Text($"{i}"));
            await Task.Delay(spacing);
            await Task.Yield();
        }
    }

    /// <summary>SignalR is connected a little before the connection is ready: a message that leaves in between reaches the server.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_end_does_not_overtake_the_last_one_while_the_connection_becomes_ready(bool isBack)
    {
        await using var server = await StartServerAsync();
        var ada = isBack ? await ConnectAsync(server) : server.Connect<ITestContract>("ada", b => b.KeepConnected(TimeSpan.FromMilliseconds(100)));
        var ready = _watch.Ready = new TaskCompletionSource();
        var asked = _watch.Asked;
        var started = isBack ? Task.FromResult(true) : ada.StartAsync();
        if (isBack) _watch.Cut();
        await Eventually.TrueAsync(() => _watch.Asked > asked);

        await ada.Notifier.ToAll().AtMostEvery(Short).NotifyAsync(t => t.Text("99"));
        await ada.Notifier.ToAll().NotifyAsync(t => t.Text("finished"));
        _watch.Ready = null;
        ready.SetResult();

        Assert.True(await started);
        await ReachedAsync("99", "finished");
    }

    [Fact]
    public async Task The_end_does_not_overtake_the_last_one_of_a_page_that_comes_back()
    {
        await using var server = await StartServerAsync();
        await using var page = await NodeClient.StartAsync(server.Url, keepConnected: true, logger: "function");
        await page.GetAsync("started");
        var ready = _watch.Ready = new TaskCompletionSource();
        var asked = _watch.Asked;
        _watch.Cut();
        await Eventually.TrueAsync(() => _watch.Asked > asked);

        await page.GetAsync("latest", 20, null, "ada", "Text", "99");
        var end = page.GetAsync("sendTo", "toUsers", new[] { "ada" }, "Text", "finished");
        _watch.Ready = null;
        ready.SetResult();
        await end;
        await ReachedAsync("ada:99", "ada:finished");
    }

    /// <summary>The callbacks run one after the other: that of the application delays those that follow.</summary>
    [Fact]
    public async Task What_was_under_way_leaves_again_even_when_a_callback_is_slow()
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        using var slow = ada.OnStateChanged(state => { if (state == HubConnectionState.Reconnecting) Thread.Sleep(2500); });
        var hold = _watch.Hold = new TaskCompletionSource();
        await ada.Notifier.ToAll().AtMostEvery(TimeSpan.FromMilliseconds(20)).NotifyAsync(t => t.Text("100"));
        await ReachedAsync("100");

        _watch.Cut();
        _watch.Hold = null;
        hold.SetException(new IOException("cut"));
        await ReachedAsync("100", "100");
        Assert.Empty(_errors);
    }

    /// <summary>SignalR then ends the calls as if the server had refused them.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_was_under_way_leaves_again_when_the_server_closes_with_an_error(bool fromPage)
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        await using var page = await NodeClient.StartAsync(server.Url, keepConnected: true, logger: "function");
        await page.GetAsync("started");
        var hold = _watch.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (fromPage) await page.GetAsync("latest", 20, null, "ada", "Text", "100");
        else await ada.Notifier.ToUsers("ada").AtMostEvery(TimeSpan.FromMilliseconds(20)).NotifyAsync(t => t.Text("100"));
        await ReachedAsync("ada:100");

        var tooLong = new string('x', 40_000);
        var refused = fromPage ? page.RunAsync("sendTo", "toUsers", new[] { "bob" }, "Text", tooLong) : ada.Notifier.ToUsers("bob").NotifyAsync(t => t.Text(tooLong));
        await Task.Delay(300);
        _watch.Hold = null;
        hold.SetException(new IOException("cut"));
        await refused;
        await ReachedAsync("ada:100", "ada:100");
    }

    /// <summary>Beyond what is remembered, a call leaves as any other: it is not lost.</summary>
    [Fact]
    public async Task However_many_keys_are_all_sent()
    {
        await using var server = await StartServerAsync();
        var ada = await ConnectAsync(server);
        for (var i = 0; i < 10_000 + 5; i++)
            await ada.Notifier.ToAll().AtMostEvery(Endless, $"{i}").NotifyAsync(t => t.Text("x"));
        await Eventually.TrueAsync(() => _watch.Texts.Length == 10_000 + 5);
        Assert.Empty(_errors);
    }
}
