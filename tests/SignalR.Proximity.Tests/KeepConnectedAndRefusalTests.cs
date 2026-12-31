using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>An absent server is waited for, a server that refuses is not. The same rules in both clients.</summary>
public abstract partial class KeepConnectedAndRefusalTests
{
    private readonly string _address = KeepConnectedTests.FreeAddress();
    private readonly Door _door = new();

    private protected abstract Task<Client> OpenAsync(string address, bool keepConnected = true, bool withToken = false, int badTokens = 0);

    private Task<TestServer> StartServerAsync() =>
        TestServer.StartAsync(e => e.MapProximity<ITestContract>(), s => { s.AddSingleton<IStartupFilter>(_door); s.AddSignalR(o => o.AddFilter(_door)); }, address: _address);

    private static async Task ReceivesAsync(TestServer server, Client client)
    {
        var before = client.Received;
        var sender = await server.ConnectAsync<ITestContract>("staff");
        await sender.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("x"));
        await Eventually.TrueAsync(() => client.Received > before, "Nothing was received.");
    }

    /// <summary>The changes of state are told in the background.</summary>
    private static async Task StatesAsync(Client client, params string[] states)
    {
        await Eventually.TrueAsync(() => client.States.Length >= states.Length);
        Assert.Equal(states, client.States);
    }

    private async Task NoMoreRequestAsync()
    {
        await Task.Delay(100);
        var asked = _door.Asked;
        await Task.Delay(450); // several times the longest delay
        Assert.Equal(asked, _door.Asked);
    }

    [Fact]
    public async Task An_absent_server_is_waited_for()
    {
        await using var client = await OpenAsync(_address);
        var started = client.StartAsync();
        await Task.Delay(1000);

        var server = await StartServerAsync();
        Assert.True(await started);
        await ReceivesAsync(server, client);
        await server.DisposeAsync();
        await Eventually.TrueAsync(() => client.States.Last() == "Reconnecting");
        await Task.Delay(1500);

        await using var next = await StartServerAsync();
        await Eventually.TrueAsync(() => client.States.Last() == "Connected");
        await ReceivesAsync(next, client);
        Assert.Equal(["Connecting", "Connected", "Reconnecting", "Connected"], client.States);
        Assert.Empty(client.Refusals);
    }

    [Theory]
    [InlineData("401", 401)]
    [InlineData("403", 403)]
    [InlineData("404", 404)]
    [InlineData("page", null)]
    public async Task A_refused_start_ends_and_can_be_done_again(string answer, int? status)
    {
        await using var server = await StartServerAsync();
        _door.Answer = answer;
        await using var client = await OpenAsync(_address);

        Assert.False(await client.StartAsync());
        await Eventually.TrueAsync(() => client.Refusals.Length == 1);
        Assert.Equal([status], client.Refusals);
        Assert.Equal(1, _door.Asked);
        await StatesAsync(client, "Connecting", "Disconnected");
        await NoMoreRequestAsync();

        _door.Answer = null;
        Assert.True(await client.StartAsync());
        await ReceivesAsync(server, client);
        Assert.Single(client.Refusals);
    }

    [Theory]
    [InlineData("401", 401, 2)]
    [InlineData("403", 403, 1)]
    [InlineData("page", null, 1)]
    public async Task A_refusal_after_a_cut_ends_the_attempts(string answer, int? status, int attempts)
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address);
        Assert.True(await client.StartAsync());

        _door.CloseWith(answer);

        await Eventually.TrueAsync(() => client.Refusals.Length == 1);
        await NoMoreRequestAsync();
        Assert.Equal([status], client.Refusals);
        Assert.Equal(attempts, _door.Asked);
        await StatesAsync(client, "Connecting", "Connected", "Reconnecting", "Disconnected");

        _door.Answer = null;
        Assert.True(await client.StartAsync());
        await ReceivesAsync(server, client);
    }

    [Fact]
    public async Task A_session_renewed_just_after_the_cut_is_not_refused()
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address);
        Assert.True(await client.StartAsync());

        _door.Next.Enqueue("401");
        _door.CloseWith(null);

        await Eventually.TrueAsync(() => client.States.Length == 4);
        Assert.Equal("Connected", client.States.Last());
        await ReceivesAsync(server, client);
        Assert.Empty(client.Refusals);
    }

    [Theory]
    [InlineData("404")] // a proxy, while the server is being replaced
    [InlineData("503")]
    [InlineData("429")]
    public async Task What_does_not_last_is_waited_for_after_a_cut(string answer)
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address);
        Assert.True(await client.StartAsync());

        _door.CloseWith(answer);
        await Eventually.TrueAsync(() => _door.Asked >= 4);
        _door.Answer = null;

        await Eventually.TrueAsync(() => client.States.Last() == "Connected");
        await ReceivesAsync(server, client);
        Assert.Empty(client.Refusals);
        Assert.Equal(answer == "404" ? 1 : 0, client.Logged("does not find the hub"));
    }

    [Fact]
    public async Task Stopping_ends_the_attempts()
    {
        await using var server = await StartServerAsync();
        _door.Answer = "503";
        await using var client = await OpenAsync(_address);
        var started = client.StartAsync();
        await Eventually.TrueAsync(() => _door.Asked >= 2);

        await client.StopAsync();

        Assert.False(await started);
        await NoMoreRequestAsync();
        Assert.Empty(client.Refusals);
        await StatesAsync(client, "Connecting", "Disconnected");
    }

    [Fact]
    public async Task By_default_a_refusal_after_a_cut_is_told_once_and_the_attempts_go_on()
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address, keepConnected: false);
        Assert.True(await client.StartAsync());

        _door.CloseWith("401");
        await Eventually.TrueAsync(() => _door.Asked >= 4);
        _door.Answer = null;

        await Eventually.TrueAsync(() => client.States.Last() == "Connected");
        await ReceivesAsync(server, client);
        Assert.Equal([401], client.Refusals);
    }

    [Fact]
    public async Task By_default_the_attempts_end_after_the_last_delay()
    {
        await using var server = await StartServerAsync();
        _door.Answer = "503";
        await using var client = await OpenAsync(_address, keepConnected: false);

        Assert.False(await client.StartAsync());

        Assert.Equal(Client.Delays.Length + 1, _door.Asked);
        Assert.Empty(client.Refusals);
    }

    [Fact]
    public async Task Each_attempt_asks_for_a_token()
    {
        await using var server = await StartServerAsync();
        _door.Answer = "503";
        await using var client = await OpenAsync(_address, withToken: true);
        var started = client.StartAsync();
        await Eventually.TrueAsync(() => _door.Asked >= 3);
        _door.Answer = "401";

        Assert.False(await started);
        Assert.Equal(_door.Asked, _door.Tokens.Distinct().Count());
        await Eventually.TrueAsync(() => client.Refusals.Length == 1);
    }

    [Fact]
    public async Task A_token_that_cannot_be_obtained_is_not_a_refusal()
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address, withToken: true, badTokens: 3);

        Assert.True(await client.StartAsync());

        Assert.Empty(client.Refusals);
        Assert.Equal(1, client.Logged("access token"));
    }

    [Fact]
    public async Task A_hub_that_fails_to_open_the_connection_is_logged_once_and_waited_for()
    {
        await using var server = await StartServerAsync();
        _door.Fails = true;
        await using var client = await OpenAsync(_address);
        var started = client.StartAsync();
        await Eventually.TrueAsync(() => _door.Asked >= 4);
        await Eventually.TrueAsync(() => client.Logged("could not be opened by its hub") == 1);

        _door.Fails = false;

        Assert.True(await started);
        await ReceivesAsync(server, client);
        Assert.Equal(1, client.Logged("could not be opened by its hub"));
    }

    [Fact]
    public async Task A_hub_that_fails_to_open_the_connection_after_a_cut_is_waited_for()
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address);
        Assert.True(await client.StartAsync());

        _door.Fails = true;
        _door.CloseWith(null);
        await Eventually.TrueAsync(() => _door.Asked >= 4, "The client gave up.");
        _door.Fails = false;

        await Eventually.TrueAsync(() => client.States.Last() == "Connected");
        await ReceivesAsync(server, client);
        Assert.Equal(1, client.Logged("could not be opened by its hub"));
        Assert.Empty(client.Refusals);
    }

    [Fact]
    public async Task The_last_call_wins_when_stopping_and_starting_quickly()
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address);
        Assert.True(await client.StartAsync());

        var first = client.StopAsync();
        var start = client.StartAsync();
        var last = client.StopAsync();
        await Task.WhenAll(first, start, last);

        Assert.False(await start);
        await Task.Delay(Eventually.Quiet);
        await Eventually.TrueAsync(() => client.States.Last() == "Disconnected");
    }

    /// <summary>Stands before the hub, and answers in its place.</summary>
    private sealed class Door : IStartupFilter, IHubFilter
    {
        private readonly ConcurrentDictionary<HttpContext, bool> _open = new();
        private int _asked;
        public volatile string? Answer;
        private int _failures;

        /// <summary>The next answers, before the usual one: "ok", "hub" for a hub that fails, or a refusal.</summary>
        public ConcurrentQueue<string> Next { get; } = new();

        /// <summary>The hub fails while it opens the connection.</summary>
        public volatile bool Fails;

        public Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next) => 
            context.Context.GetHttpContext()!.Request.Headers["username"] == "staff" || !Fails && Interlocked.Exchange(ref _failures, 0) == 0 ? next(context) : throw new HubException("not yet");

        public ConcurrentQueue<string> Tokens { get; } = new();

        /// <summary>The attempts of the client since the last cut.</summary>
        public int Asked => _asked;

        public void CloseWith(string? answer)
        {
            Answer = answer;
            _asked = 0;
            foreach (var context in _open.Keys) context.Abort();
        }

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, following) =>
            {
                if (context.Request.Path == "/login")
                {
                    context.Response.ContentType = "text/html";
                    await context.Response.WriteAsync("<!DOCTYPE html><title>Sign in</title>");
                    return;
                }
                if (context.Request.Headers["username"] == "staff")
                {
                    await following(context);
                    return;
                }
                if (context.Request.Path.Value!.EndsWith("/negotiate"))
                {
                    if (context.Request.Headers.Authorization is [{ } token]) Tokens.Enqueue(token);
                    if (Next.TryDequeue(out var answer))
                    {
                        Interlocked.Exchange(ref _failures, answer == "hub" ? 1 : 0);
                        if (answer is "ok" or "hub") answer = null;
                    }
                    else
                    {
                        answer = Answer;
                    }
                    Interlocked.Increment(ref _asked);
                    if (answer == "page")
                        context.Response.Redirect("/login");
                    else if (answer != null)
                        context.Response.StatusCode = int.Parse(answer);
                    if (answer != null) return;
                }
                _open[context] = true;
                try { await following(context); }
                finally { _open.TryRemove(context, out _); }
            });
            next(app);
        };
    }

    private protected abstract class Client : IAsyncDisposable
    {
        /// <summary>Without KeepConnected.</summary>
        public static readonly int[] Delays = [10, 50, 50, 50, 50, 50, 50, 50, 50, 50, 50, 50];

        /// <summary>True when connected.</summary>
        public abstract Task<bool> StartAsync();
        public abstract Task StopAsync();
        public abstract Task JoinAsync(string group);
        /// <summary>A callback of OnRefused and another of OnConnected that fail.</summary>
        public abstract Task AddCarelessCallbacksAsync();
        public abstract int Received { get; }
        public abstract string[] States { get; }
        public abstract int?[] Refusals { get; }
        public abstract int Logged(string text);
        public abstract ValueTask DisposeAsync();
    }
}

public sealed class DotNetKeepConnectedAndRefusalTests : KeepConnectedAndRefusalTests
{
    private protected override Task<Client> OpenAsync(string address, bool keepConnected = true, bool withToken = false, int badTokens = 0) =>
        Task.FromResult<Client>(new DotNetClient(address, keepConnected ? TimeSpan.FromMilliseconds(100) : null, withToken, true, badTokens));

    [Fact]
    public async Task A_start_from_the_callback_is_a_new_one()
    {
        await using var server = await TestServer.StartAsync(_ => { });
        var client = new DotNetClient(server.Url, keepConnected: true, withToken: false);
        var again = new TaskCompletionSource<bool>();
        client.Connection.OnRefused(async _ => again.TrySetResult(await client.Connection.StartAsync()));

        Assert.False(await client.StartAsync());

        Assert.False(await again.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        await Eventually.TrueAsync(() => client.States.Length >= 4);
        Assert.Equal(["Connecting", "Disconnected", "Connecting", "Disconnected"], client.States.Take(4));
        await client.DisposeAsync();
    }

    [Fact]
    public async Task Without_callback_a_refusal_goes_to_the_logger()
    {
        await using var server = await TestServer.StartAsync(_ => { });
        await using var client = new DotNetClient(server.Url, keepConnected: true, withToken: false, follows: false);

        Assert.False(await client.StartAsync());

        await Eventually.TrueAsync(() => client.Logged("The server refuses the connection of") == 1);
    }

    [Fact]
    public async Task A_very_long_server_timeout_is_accepted()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        await using var client = new DotNetClient(server.Url, TimeSpan.FromMilliseconds(100), serverTimeout: TimeSpan.FromDays(60));

        Assert.True(await client.StartAsync().WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void A_delay_must_be_positive() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new DotNetClient("http://localhost", TimeSpan.Zero));

    private static IRetryPolicy PolicyOf(Action<IProximityEndPointBuilder> configure)
    {
        IRetryPolicy? policy = null;
        var services = new ServiceCollection();
        IServiceCollectionExtensions.AddProximity(services, (_, p) => p.AddEndPoint(b =>
        {
            configure(b);
            policy = b.Services.BuildServiceProvider().GetRequiredService<IRetryPolicy>();
        }));
        services.BuildServiceProvider().GetRequiredService<IProximityEndPoint>();
        return policy!;
    }

    [Theory]
    [InlineData(0, 500, 1000)]
    [InlineData(1, 1000, 2000)]
    [InlineData(3, 4000, 8000)]
    [InlineData(5, 15000, 30000)]
    [InlineData(100, 15000, 30000)]
    [InlineData(1_000_000, 15000, 30000)]
    public void The_delay_grows_up_to_thirty_seconds_and_never_ends(long attempts, int least, int most)
    {
        var policy = PolicyOf(b => b.KeepConnected());
        for (var i = 0; i < 50; i++)
            Assert.InRange(policy.NextRetryDelay(new RetryContext { PreviousRetryCount = attempts })!.Value.TotalMilliseconds, least, most);
    }

    [Fact]
    public void The_last_choice_of_a_policy_wins()
    {
        var after = new RetryContext { PreviousRetryCount = 1 };
        Assert.Null(PolicyOf(b => b.KeepConnected().UseRetryPolicy([TimeSpan.Zero])).NextRetryDelay(after));
        Assert.NotNull(PolicyOf(b => b.UseRetryPolicy([TimeSpan.Zero]).KeepConnected()).NextRetryDelay(after));
    }

    [Fact]
    public async Task Cancelling_a_start_ends_the_attempts()
    {
        await using var client = new DotNetClient(KeepConnectedTests.FreeAddress(), keepConnected: true, withToken: false);
        using var cancellation = new CancellationTokenSource(300);

        Assert.False(await client.Connection.StartAsync(cancellation.Token));
        Assert.False(await client.Connection.StartAsync(new CancellationToken(canceled: true)));

        await Eventually.TrueAsync(() => client.States.LastOrDefault() == "Disconnected");
        Assert.Empty(client.Refusals);
    }

    [Fact]
    public async Task An_ended_subscription_is_not_called()
    {
        await using var server = await TestServer.StartAsync(_ => { });
        await using var client = new DotNetClient(server.Url, keepConnected: true, withToken: false);
        var called = false;
        client.Connection.OnRefused(_ => { called = true; }).Dispose();

        Assert.False(await client.StartAsync());

        await Eventually.TrueAsync(() => client.Refusals.Length == 1);
        Assert.False(called);
    }

    private sealed class ErrorLog : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Messages.Enqueue(formatter(state, exception));
        public void Dispose() { }
    }

    private sealed class DotNetClient : Client
    {
        private readonly TextReceiver _receiver = new();
        private readonly ConcurrentQueue<string> _states = new();
        private readonly ConcurrentQueue<int?> _refusals = new();
        private readonly ErrorLog _log = new();

        public DotNetClient(string address, bool keepConnected, bool withToken, bool follows = true)
            : this(address, keepConnected ? TimeSpan.FromMilliseconds(100) : null, withToken, follows) { }

        public DotNetClient(string address, TimeSpan? maxDelay, bool withToken = false, bool follows = true, int badTokens = 0, TimeSpan? serverTimeout = null)
        {
            var services = new ServiceCollection();
            services.AddLogging(l => l.AddProvider(_log));
            IServiceCollectionExtensions.AddProximity(services, (_, p) => p.AddEndPoint(b =>
            {
                b.UseUrlBase(address);
                if (serverTimeout != null) b.ConfigureHubConnectionBuilder(h => h.WithServerTimeout(serverTimeout.Value));
                if (maxDelay != null) b.KeepConnected(maxDelay);
                else b.UseRetryPolicy([.. Delays.Select(d => TimeSpan.FromMilliseconds(d))]);
            }));
            var tokens = 0;
            Connection = services.BuildServiceProvider().GetRequiredService<IProximityEndPoint>().Connect<ITestContract>(o =>
            {
                if (withToken) o.AccessTokenProvider = () => Interlocked.Increment(ref tokens) is var n && n > badTokens
                    ? Task.FromResult<string?>($"t{n}")
                    : throw new HttpRequestException("no token", null, HttpStatusCode.NotFound);
            });
            Connection.Client.Attach(_receiver);
            Connection.OnStateChanged(s => _states.Enqueue(s.ToString()));
            if (follows) Connection.OnRefused(r => _refusals.Enqueue((int?)r.StatusCode));
        }

        public IConnection<ITestContract> Connection { get; }
        public override Task<bool> StartAsync() => Connection.StartAsync();
        public override Task StopAsync() => Connection.StopAsync();
        public override Task JoinAsync(string group) => Connection.Client.JoinGroupsAsync(group);
        public override Task AddCarelessCallbacksAsync()
        {
            Connection.OnRefused(new Action<ConnectionRefusal>(_ => throw new InvalidOperationException("careless")));
            Connection.OnRefused(async _ => { await Task.Yield(); throw new InvalidOperationException("careless later"); });
            return Task.CompletedTask;
        }
        public override int Received => _receiver.Received.Length;
        public override string[] States => [.. _states];
        public override int?[] Refusals => [.. _refusals];
        public override int Logged(string text) => _log.Messages.Count(m => m.Contains(text));
        public override async ValueTask DisposeAsync() => await Connection.StopAsync();
    }
}

public sealed class PageKeepConnectedAndRefusalTests : KeepConnectedAndRefusalTests
{
    private protected override async Task<Client> OpenAsync(string address, bool keepConnected = true, bool withToken = false, int badTokens = 0) =>
        new PageClient(await NodeClient.StartAsync(address, keepConnected, delays: keepConnected ? null : Client.Delays, waits: true, badTokens: withToken ? badTokens : null));

    [Fact]
    public async Task Without_callback_a_refusal_after_a_cut_is_logged()
    {
        var address = KeepConnectedTests.FreeAddress();
        var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(), address: address);
        await using var client = new PageClient(await NodeClient.StartAsync(address, keepConnected: true, waits: true));
        await client.Node.GetAsync("ignoreRefusals");
        Assert.True(await client.StartAsync());
        await server.DisposeAsync();

        await using var closed = await TestServer.StartAsync(_ => { }, s => s.AddSingleton<IStartupFilter>(new Forbidden()), address: address);

        await Eventually.TrueAsync(() => client.States.Last() == "Disconnected");
        Assert.Equal(1, client.Logged("The server refuses the connection of"));
    }

    private sealed class Forbidden : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app => app.Run(c =>
        {
            c.Response.StatusCode = (int)HttpStatusCode.Forbidden;
            return Task.CompletedTask;
        });
    }

    private sealed class PageClient(NodeClient node) : Client
    {
        public NodeClient Node => node;
        public override async Task<bool> StartAsync() => !(await node.RunAsync("start")).TryGetProperty("error", out _);
        public override Task StopAsync() => node.GetAsync("stop");
        public override Task JoinAsync(string group) => node.GetAsync("join", group);
        public override Task AddCarelessCallbacksAsync() => node.GetAsync("addCarelessCallbacks");
        public override int Received => node.Received.Length;
        public override string[] States => node.States;
        public override int?[] Refusals => [.. node.Named("refused").Select(e => e.TryGetProperty("statusCode", out var s) ? s.GetInt32() : (int?)null)];
        public override int Logged(string text) => node.Errors.Count(e => e.Contains(text));
        public override ValueTask DisposeAsync() => node.DisposeAsync();
    }
}
