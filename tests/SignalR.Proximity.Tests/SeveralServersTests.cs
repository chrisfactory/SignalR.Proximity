using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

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
        (_ada, _bob) = (await _first.ConnectAsync<ITestContract>("ada"), await _second.ConnectAsync<ITestContract>("bob", b => b.UseRetryPolicy([TimeSpan.Zero, TimeSpan.FromMilliseconds(200)])));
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
        Assert.Equal(For("ada"), _atAda.Received);
        Assert.Equal(For("bob"), _atBob.Received);
        Assert.Equal(For("program"), _atProgram.Received);
        Assert.Equal(For("page"), AtPage());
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

    [RedisFact]
    public async Task A_cut_only_concerns_the_server_that_is_asked()
    {
        var states = new ConcurrentQueue<HubConnectionState>();
        _bob.OnStateChanged(states.Enqueue);
        async Task CutAsync(TestServer server)
        {
            var management = server.Services.GetRequiredService<IProximityEndPoint>().Connect<IProximityManagement>();
            Assert.True(await management.StartAsync());
            await management.Notifier.ToUsers("bob").NotifyAndWaitAsync(m => m.Disconnect()).WaitAsync(TimeSpan.FromSeconds(10));
            await management.StopAsync();
        }

        await CutAsync(_first);
        await Task.Delay(Eventually.Quiet);
        Assert.Empty(states);

        await CutAsync(_second);
        await Eventually.TrueAsync(() => states.Count >= 2);
        Assert.Equal([HubConnectionState.Reconnecting, HubConnectionState.Connected], states);
    }
}
