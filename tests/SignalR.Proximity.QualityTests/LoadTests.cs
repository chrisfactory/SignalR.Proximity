using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;
using Xunit.Abstractions;

namespace SignalR.Proximity.Tests;

/// <summary>Many clients and many messages at once, and what the library costs compared with SignalR alone.</summary>
public class LoadTests(ITestOutputHelper output)
{
    private static Task<TestServer> StartAsync() => TestServer.StartAsync(e =>
    {
        e.MapProximity<ITestContract>();
        e.MapProximityManagement();
    }, s => IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint()));

    private static IProximityEndPoint RemoteOf(TestServer server)
    {
        var services = new ServiceCollection();
        IServiceCollectionExtensions.AddProximity(services, (_, p) => p.AddEndPoint(b => b.UseUrlBase(server.Url).UseRetryPolicy([TimeSpan.Zero, TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1)])));
        return services.BuildServiceProvider().GetRequiredService<IProximityEndPoint>();
    }

    /// <summary>Every client sends to every client: each message arrives once, in the order of its sender.</summary>
    [Fact]
    public async Task Everyone_talks_to_everyone()
    {
        const int clients = 50;
        var messages = 40 * Memory.Scale;
        await using var server = await StartAsync();
        var endPoint = RemoteOf(server);
        var receivers = Enumerable.Range(0, clients).Select(_ => new TextReceiver()).ToArray();
        var connections = receivers.Select(r => { var c = endPoint.Connect<ITestContract>(); c.Client.Attach(r); return c; }).ToArray();
        Assert.All(await Task.WhenAll(connections.Select(c => c.StartAsync())), Assert.True);

        await Task.WhenAll(connections.Select(async (c, sender) =>
        {
            for (var i = 0; i < messages; i++)
                await c.Notifier.ToAll().NotifyAsync(t => t.Text($"{sender} {i}"));
        }));

        await Eventually.TrueAsync(() => receivers.All(r => r.Received.Length >= clients * messages), "Messages are missing.");
        foreach (var receiver in receivers)
            foreach (var bySender in receiver.Received.GroupBy(t => t.Split(' ')[0]))
                Assert.Equal(Enumerable.Range(0, messages), bySender.Select(t => int.Parse(t.Split(' ')[1])));
        await Task.WhenAll(connections.Select(c => c.StopAsync()));
    }

    /// <summary>What was accepted by NotifyAndWaitAsync arrives at the one who stays, whatever happens to the others.</summary>
    [Fact]
    public async Task Nothing_is_lost_while_clients_are_cut()
    {
        const int senders = 20;
        var messages = 300 * Memory.Scale;
        await using var server = await StartAsync();
        var local = server.Services.GetRequiredService<IProximityEndPoint>();
        var (listener, received) = (local.Connect<ITestContract>(), new TextReceiver());
        listener.Client.Attach(received);
        Assert.True(await listener.StartAsync());
        var management = local.Connect<IProximityManagement>();
        Assert.True(await management.StartAsync());
        var endPoint = RemoteOf(server);
        var connections = Enumerable.Range(0, senders).Select(i => endPoint.Connect<ITestContract>(o => o.Headers["username"] = $"sender{i}")).ToArray();
        Assert.All(await Task.WhenAll(connections.Select(c => c.StartAsync())), Assert.True);
        var accepted = new ConcurrentBag<string>();
        var cuts = 0;

        var sending = Task.WhenAll(connections.Select(async (c, sender) =>
        {
            for (var i = 0; i < messages; i++)
            {
                var text = $"{sender} {i}";
                try
                {
                    await c.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text(text));
                    accepted.Add(text);
                }
                catch (Exception)
                {
                    // Cut meanwhile: the sender knows it, and goes on once it is back.
                    await Eventually.TrueAsync(() => c.State == HubConnectionState.Connected, "A sender does not come back.");
                }
            }
        }));
        for (; !sending.IsCompleted; cuts++)
        {
            await management.Notifier.ToUsers($"sender{cuts % senders}").NotifyAndWaitAsync(m => m.Disconnect());
            await Task.Delay(5);
        }
        await sending;

        output.WriteLine($"{cuts} cuts, {accepted.Count} of {senders * messages} accepted");
        Assert.True(cuts > 5, "Not enough cuts to prove anything.");
        await Eventually.TrueAsync(() => accepted.Except(received.Received).Any() == false, "An accepted message is lost.");
        Assert.Equal(received.Received.Length, received.Received.Distinct().Count());
        await Task.WhenAll(connections.Select(c => c.StopAsync()));
    }

    /// <summary>What is sent to a screen never leaves.</summary>
    private sealed class Stuck<THub>(ILogger<DefaultHubLifetimeManager<THub>> logger) : Backplane<THub>(logger) where THub : Hub
    {
        public override Task SendConnectionAsync(string c, string n, object?[] a, CancellationToken t = default) =>
            typeof(THub).Name == "MonitoringHub" ? Task.Delay(Timeout.Infinite, t) : base.SendConnectionAsync(c, n, a, t);
    }

    /// <summary>Its queue does not grow for ever, and it slows nobody down.</summary>
    [Fact]
    public async Task A_screen_too_slow_is_closed()
    {
        await using var server = await TestServer.StartAsync(e =>
        {
            e.MapProximity<ITestContract>();
            e.MapProximityMonitoring();
        }, s =>
        {
            s.AddSingleton(typeof(HubLifetimeManager<>), typeof(Stuck<>));
            IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint());
        });
        var feed = server.Services.GetRequiredService(typeof(IProximityHubBuilder).Assembly.GetTypes().Single(t => t.Name == "MonitoringFeed"));
        var limit = feed.GetType().GetField("_limit", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.Equal(10_000, limit.GetValue(feed));
        limit.SetValue(feed, 200);
        var endPoint = RemoteOf(server);
        var screen = server.Services.GetRequiredService<IProximityEndPoint>().Connect<IProximityMonitoring>();
        Assert.True(await screen.StartAsync());
        // Two changes each. The real limit would take 5,000 visitors, and the network ports of the machine.
        await Parallel.ForEachAsync(Enumerable.Range(0, 110), new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (i, _) =>
        {
            if (i == 60) Assert.Equal(HubConnectionState.Connected, screen.State);
            var visitor = endPoint.Connect<ITestContract>();
            Assert.True(await visitor.StartAsync());
            await visitor.StopAsync();
        });

        await Eventually.TrueAsync(() => screen.State == HubConnectionState.Disconnected, "The screen is not closed.");
    }

    /// <summary>What an application would write without the library.</summary>
    private sealed class PlainHub : Hub
    {
        public Task Send(string value) => Clients.All.SendAsync("Text", value);
    }

    /// <summary>A ratio with SignalR alone, both measured in turn on the same machine: a number of milliseconds would depend on the machine.</summary>
    [Theory]
    // Twice as much from one run to the next on a small machine. Waiting for each answer would make it 30.
    [InlineData("in a row", 8000, 12)]
    [InlineData("one by one", 300, 2.5)]
    [InlineData("start", 40, 2)]
    public async Task Costs_little_more_than_SignalR_alone(string what, int count, double allowed)
    {
        await using var server = await TestServer.StartAsync(e =>
        {
            e.MapProximity<ITestContract>();
            e.MapHub<PlainHub>("/plain");
        });
        var endPoint = RemoteOf(server);
        HubConnection Plain() => new HubConnectionBuilder().WithUrl($"{server.Url}/plain").Build();
        var received = 0;
        var ours = endPoint.Connect<ITestContract>();
        ours.Client.Attach(new TextReceiver(value => { Interlocked.Increment(ref received); return value; }));
        Assert.True(await ours.StartAsync());
        await using var alone = Plain();
        alone.On<string>("Text", _ => Interlocked.Increment(ref received));
        await alone.StartAsync();

        async Task OursAsync()
        {
            for (var i = 0; i < count; i++)
                if (what == "in a row")
                    await ours.Notifier.ToAll().NotifyAsync(t => t.Text("x"));
                else if (what == "one by one")
                    await ours.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("x"));
                else
                {
                    var connection = endPoint.Connect<ITestContract>();
                    Assert.True(await connection.StartAsync());
                    await connection.StopAsync();
                }
        }
        async Task AloneAsync()
        {
            // With the same promise: the sender knows what the server refuses, which SendAsync would not tell.
            var answers = new List<Task>();
            for (var i = 0; i < count; i++)
                if (what == "in a row")
                    answers.Add(alone.InvokeAsync("Send", "x"));
                else if (what == "one by one")
                    await alone.InvokeAsync("Send", "x");
                else
                {
                    await using var connection = Plain();
                    await connection.StartAsync();
                    await connection.StopAsync();
                }
            await Task.WhenAll(answers);
        }
        async Task<double> TimeAsync(Func<Task> run)
        {
            received = 0;
            var watch = Stopwatch.StartNew();
            await run();
            while (what != "start" && Volatile.Read(ref received) < count)
                await Task.Delay(1);
            return watch.Elapsed.TotalMilliseconds;
        }

        // The best of several turns: the machine may be busy with something else during one of them.
        var (best, reference) = (double.MaxValue, double.MaxValue);
        for (var turn = 0; turn < 8; turn++)
        {
            best = Math.Min(best, await TimeAsync(OursAsync));
            reference = Math.Min(reference, await TimeAsync(AloneAsync));
        }

        // A server that stops while a client comes back waits for it.
        await ours.StopAsync();
        output.WriteLine($"{what}: {best / count * 1000:F0} us each, {reference / count * 1000:F0} for SignalR alone, ratio {best / reference:F2}, {allowed} allowed");
        Assert.True(best <= reference * allowed, $"{what}: {best / reference:F2} times the cost of SignalR alone, {allowed} allowed.");
    }
}
