using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace SignalR.Proximity.Tests;

/// <summary>Needs a real Redis, whose address is in PROXIMITY_TEST_REDIS: the CI has one.</summary>
public sealed class RedisFactAttribute : FactAttribute
{
    public static readonly string? Address = Environment.GetEnvironmentVariable("PROXIMITY_TEST_REDIS");

    public RedisFactAttribute()
    {
        if (string.IsNullOrEmpty(Address)) Skip = "PROXIMITY_TEST_REDIS does not give the address of a Redis server.";
    }
}

/// <summary>As <see cref="RedisFactAttribute"/>.</summary>
public sealed class RedisTheoryAttribute : TheoryAttribute
{
    public RedisTheoryAttribute() => Skip = new RedisFactAttribute().Skip;
}

/// <summary>Two servers that share their messages through Redis: ada and the page are on the first, bob and the program of the hub on the second.</summary>
public sealed class SeveralServersTests : IAsyncLifetime
{
    private readonly string _channel = $"proximity-{Guid.NewGuid():N}";
    private readonly TextReceiver _atAda = new(), _atBob = new(), _atProgram = new();
    private TestServer _first = null!, _second = null!;
    private IConnection<ITestContract> _ada = null!, _bob = null!, _program = null!;
    private NodeClient _page = null!;

    private Task<TestServer> StartAsync() => TestServer.StartAsync(e =>
    {
        e.MapProximity<ITestContract>();
        e.MapProximityManagement();
    }, s =>
    {
        s.AddSignalR().AddStackExchangeRedis(RedisFactAttribute.Address!, o => o.Configuration.ChannelPrefix = StackExchange.Redis.RedisChannel.Literal(_channel));
        IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint());
    });

    public async Task InitializeAsync()
    {
        if (RedisFactAttribute.Address is not { Length: > 0 }) return;
        (_first, _second) = (await StartAsync(), await StartAsync());
        static void ComeBack(IProximityEndPointBuilder b) => b.UseRetryPolicy([TimeSpan.Zero, TimeSpan.FromMilliseconds(200)]);
        (_ada, _bob) = (await _first.ConnectAsync<ITestContract>("ada", ComeBack), await _second.ConnectAsync<ITestContract>("bob", ComeBack));
        _program = _second.Services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>();
        Assert.True(await _program.StartAsync());
        _page = await NodeClient.StartAsync(_first.Url);
        _ada.Client.Attach(_atAda);
        _bob.Client.Attach(_atBob);
        _program.Client.Attach(_atProgram);
    }

    public async Task DisposeAsync()
    {
        if (_first == null) return;
        await _page.DisposeAsync();
        await _program.StopAsync();
        await _first.DisposeAsync();
        await _second.DisposeAsync();
    }

    [RedisFact]
    public async Task Each_target_is_reached_wherever_it_is_connected()
    {
        await _bob.Client.JoinGroupsAsync("red");
        await _page.GetAsync("join", "red");
        var (ada, program) = (_ada.Notifier, _program.Notifier);
        var cases = new (INotifierCaller<ITestContract> To, string Expected)[]
        {
            (ada.ToAll(), "ada,bob,page,program"),
            (ada.ToOthers(), "bob,page,program"),
            (ada.ToAllExcept(_bob.ConnectionId!), "ada,page,program"),
            (ada.ToUsers("bob"), "bob"),
            (ada.ToUsers("bob", "node"), "bob,page"),
            (ada.ToClients(_bob.ConnectionId!), "bob"),
            (ada.ToGroups("red"), "bob,page"),
            (program.ToAll(), "ada,bob,page,program"),
            (program.ToGroups("red"), "bob,page"),
        };

        // Each message says who should have it.
        for (var i = 0; i < cases.Length; i++)
            await cases[i].To.NotifyAndWaitAsync(t => t.Text($"{i}:{cases[i].Expected}"));

        string[] For(string who) => [.. cases.Select((c, i) => (c.Expected, Text: $"{i}:{c.Expected}")).Where(c => c.Expected.Split(',').Contains(who)).Select(c => c.Text)];
        string[] AtPage() => [.. _page.Received.Select(r => r.ToString()).Select(r => cases.Select((c, i) => $"{i}:{c.Expected}").Single(r.Contains))];
        await Eventually.TrueAsync(() => _atAda.Received.Length == For("ada").Length && _atBob.Received.Length == For("bob").Length
            && _atProgram.Received.Length == For("program").Length && _page.Received.Length == For("page").Length);
        await Task.Delay(Eventually.Quiet);
        // Redis keeps the order of one target, not the one between two targets.
        Assert.Equal(For("ada"), _atAda.Received.Order());
        Assert.Equal(For("bob"), _atBob.Received.Order());
        Assert.Equal(For("program"), _atProgram.Received.Order());
        Assert.Equal(For("page"), AtPage().Order());
    }

    [RedisFact]
    public async Task The_order_is_kept_from_one_server_to_the_other()
    {
        var texts = Enumerable.Range(0, 2000).Select(i => $"{i}").ToArray();

        foreach (var text in texts)
            await _ada.Notifier.ToUsers("bob").NotifyAsync(t => t.Text(text));

        await Eventually.TrueAsync(() => _atBob.Received.Length == texts.Length);
        Assert.Equal(texts, _atBob.Received);
    }

    private static async Task CutAsync(TestServer server, Func<INotifier<IProximityManagement>, INotifierCaller<IProximityManagement>> to, params string[] contracts)
    {
        var management = server.Services.GetRequiredService<IProximityEndPoint>().Connect<IProximityManagement>();
        Assert.True(await management.StartAsync());
        await to(management.Notifier).NotifyAndWaitAsync(m => { if (contracts.Length == 0) m.Disconnect(); else m.Disconnect(contracts); });
        await management.StopAsync();
    }

    [RedisTheory]
    [InlineData("user")]
    [InlineData("client")]
    [InlineData("group")]
    [InlineData("contract")]
    public async Task A_client_is_cut_once_whatever_the_server_that_is_asked(string target)
    {
        await _bob.Client.JoinGroupsAsync("red");
        var (atAda, atBob) = (new ConcurrentQueue<HubConnectionState>(), new ConcurrentQueue<HubConnectionState>());
        _ada.OnStateChanged(atAda.Enqueue);
        _bob.OnStateChanged(atBob.Enqueue);

        foreach (var (server, cuts) in new[] { (_first, 1), (_second, 2) })
        {
            await (target switch
            {
                "user" => CutAsync(server, n => n.ToUsers("bob")),
                "client" => CutAsync(server, n => n.ToClients(_bob.ConnectionId!)),
                "group" => CutAsync(server, n => n.ToGroups("red")),
                _ => CutAsync(server, n => n.ToUsers("bob"), ContractName.Of<ITestContract>()),
            });
            await Eventually.TrueAsync(() => atBob.Count >= cuts * 2);
            await Task.Delay(Eventually.Quiet);
            Assert.Equal(Enumerable.Repeat(new[] { HubConnectionState.Reconnecting, HubConnectionState.Connected }, cuts).SelectMany(s => s), atBob);
        }
        Assert.Empty(atAda);
    }

    [RedisFact]
    public async Task Everyone_is_cut_on_every_server()
    {
        var (atAda, atBob) = (new ConcurrentQueue<HubConnectionState>(), new ConcurrentQueue<HubConnectionState>());
        _ada.OnStateChanged(atAda.Enqueue);
        _bob.OnStateChanged(atBob.Enqueue);

        await CutAsync(_first, n => n.ToAll());

        await Eventually.TrueAsync(() => atAda.Contains(HubConnectionState.Reconnecting) && atBob.Contains(HubConnectionState.Reconnecting));
        await Eventually.TrueAsync(() => _ada.State == HubConnectionState.Connected && _bob.State == HubConnectionState.Connected);
        Assert.Equal(HubConnectionState.Connected, _program.State);
    }

    [RedisFact]
    public async Task No_client_reaches_what_the_servers_tell_each_other()
    {
        using var http = new HttpClient();

        var answer = await http.PostAsync($"{_first.Url}/proximity/server-cuts/negotiate", null);

        Assert.Equal(System.Net.HttpStatusCode.NotFound, answer.StatusCode);
    }
}

/// <summary>Without a real Redis.</summary>
public class SharedCutsTests
{
    private static Task<TestServer> StartAsync(Type? backplane, ILoggerProvider? logs = null) => TestServer.StartAsync(e =>
    {
        e.MapProximity<ITestContract>();
        e.MapProximityManagement();
    }, s =>
    {
        if (backplane != null) s.AddSingleton(typeof(HubLifetimeManager<>), backplane);
        IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint());
    }, logs: logs);

    /// <summary>Cannot tell the other servers.</summary>
    private sealed class Broken<THub>(ILogger<DefaultHubLifetimeManager<THub>> logger) : Backplane<THub>(logger) where THub : Hub
    {
        public override Task SendAllExceptAsync(string n, object?[] a, IReadOnlyList<string> e, CancellationToken t = default) => Task.FromException(new TimeoutException("no backplane"));
    }

    /// <summary>Accepts nobody: as a Redis that is down when the application starts.</summary>
    private sealed class Down<THub>(ILogger<DefaultHubLifetimeManager<THub>> logger) : Backplane<THub>(logger) where THub : Hub
    {
        public override Task OnConnectedAsync(HubConnectionContext c) => typeof(THub).Name == "ServerCutsHub" ? Task.FromException(new TimeoutException("no backplane")) : base.OnConnectedAsync(c);
    }

    private static async Task<Exception?> CutAsync(TestServer server)
    {
        var ada = await server.ConnectAsync<ITestContract>("ada");
        var management = server.Services.GetRequiredService<IProximityEndPoint>().Connect<IProximityManagement>();
        Assert.True(await management.StartAsync());
        var error = await Record.ExceptionAsync(() => management.Notifier.ToUsers("ada").NotifyAndWaitAsync(m => m.Disconnect()));
        await Eventually.TrueAsync(() => ada.State == HubConnectionState.Disconnected);
        return error;
    }

    [Fact]
    public async Task When_the_others_cannot_be_told_this_server_cuts_and_the_caller_knows()
    {
        await using var server = await StartAsync(typeof(Broken<>));

        var error = await CutAsync(server);

        Assert.Contains("the other servers could not be told", Assert.IsType<HubException>(error).Message);
    }

    [Fact]
    public async Task An_application_starts_and_works_while_its_backplane_is_down()
    {
        var logs = new SendingTests.AllLogs();
        await using var server = await StartAsync(typeof(Down<>), logs);

        Assert.Contains(logs.Problems, p => p.Contains("does not hear the others yet"));
        Assert.IsType<HubException>(await CutAsync(server));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_lone_server_cuts_with_or_without_a_backplane(bool shared)
    {
        await using var server = await StartAsync(shared ? typeof(Backplane<>) : null);

        Assert.Null(await CutAsync(server));
    }
}
