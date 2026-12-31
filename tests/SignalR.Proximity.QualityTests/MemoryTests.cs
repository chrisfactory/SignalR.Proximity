using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;
using Xunit.Abstractions;

namespace SignalR.Proximity.Tests;

/// <summary>What is over leaves nothing in memory. The server and the .NET clients share the process: both sides are measured.</summary>
public class MemoryTests(ITestOutputHelper output)
{
    /// <summary>What to compare with. It must not be a hub of the library, whose own leaks would then be on both sides.</summary>
    private sealed class PlainHub : Hub
    {
        // As a network failure: the client comes back.
        public void Cut() => Context.GetHttpContext()!.Abort();
    }

    private static Task<TestServer> StartAsync() => TestServer.StartAsync(e =>
    {
        e.MapHub<PlainHub>("/plain");
        e.MapProximity<ITestContract>();
        e.MapProximityMonitoring();
        e.MapProximityManagement();
    }, s => IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint()));

    private static IProximityEndPoint EndPointOf(TestServer server, HubLocation location)
    {
        if (location == HubLocation.Local)
            return server.Services.GetRequiredService<IProximityEndPoint>();
        var services = new ServiceCollection();
        IServiceCollectionExtensions.AddProximity(services, (_, p) => p.AddEndPoint(b => b.UseUrlBase(server.Url).UseRetryPolicy([TimeSpan.Zero, TimeSpan.FromMilliseconds(100)])));
        return services.BuildServiceProvider().GetRequiredService<IProximityEndPoint>();
    }

    private static async Task AloneAsync(TestServer server)
    {
        await using var alone = new HubConnectionBuilder().WithUrl($"{server.Url}/plain").Build();
        await alone.StartAsync();
        await alone.StopAsync();
    }

    /// <summary>Otherwise the tests below would prove nothing.</summary>
    [Theory]
    [InlineData(500)]
    [InlineData(5000)]
    public async Task A_leak_is_seen(int size)
    {
        var leak = new List<byte[]>();

        var growth = await Memory.GrowthAsync(() => { leak.Add(new byte[size]); return Task.CompletedTask; }, 5_000_000 / size);

        Assert.InRange(growth, size * 0.8, size * 1.5);
        GC.KeepAlive(leak);
    }

    [Theory]
    [InlineData(HubLocation.Local)]
    [InlineData(HubLocation.Remote)]
    public async Task Connections_opened_then_closed(HubLocation location)
    {
        await using var server = await StartAsync();
        var endPoint = EndPointOf(server, location);

        async Task RoundAsync()
        {
            var connection = endPoint.Connect<ITestContract>(o => o.Headers["username"] = Guid.NewGuid().ToString());
            connection.Client.Attach(new TextReceiver());
            connection.OnConnected(() => { });
            Assert.True(await connection.StartAsync());
            await connection.Client.JoinGroupsAsync(Guid.NewGuid().ToString());
            await connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("x"));
            await connection.StopAsync();
        }

        if (location == HubLocation.Local)
            await Memory.AssertStableAsync(output, RoundAsync, 60, 1000);
        else
            await Memory.AssertNoMoreThanSignalRAsync(output, RoundAsync, () => AloneAsync(server), 60, 1500);
    }

    [Theory]
    [InlineData(HubLocation.Local)]
    [InlineData(HubLocation.Remote)]
    public async Task A_connection_stopped_and_forgotten_is_released(HubLocation location)
    {
        await using var server = await StartAsync();
        var endPoint = EndPointOf(server, location);

        var (connection, receiver) = await UseAsync(endPoint);

        await Eventually.TrueAsync(() => { Memory.Collect(); return !connection.IsAlive && !receiver.IsAlive; }, "Something still holds the connection or its receiver.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<(WeakReference, WeakReference)> UseAsync(IProximityEndPoint endPoint)
    {
        var (connection, receiver) = (endPoint.Connect<ITestContract>(), new TextReceiver());
        connection.Client.Attach(receiver);
        Assert.True(await connection.StartAsync());
        await connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("x"));
        await connection.StopAsync();
        return (new WeakReference(connection), new WeakReference(receiver));
    }

    [Fact]
    public async Task A_connection_started_and_stopped_again_and_again()
    {
        await using var server = await StartAsync();
        var connection = EndPointOf(server, HubLocation.Remote).Connect<ITestContract>();

        await Memory.AssertNoMoreThanSignalRAsync(output, async () =>
        {
            Assert.True(await connection.StartAsync());
            await connection.StopAsync();
        }, () => AloneAsync(server), 60, 1500);
    }

    [Theory]
    [InlineData(HubLocation.Local)]
    [InlineData(HubLocation.Remote)]
    public async Task Subscriptions_and_groups_come_and_go(HubLocation location)
    {
        await using var server = await StartAsync();
        var connection = EndPointOf(server, location).Connect<ITestContract>();
        Assert.True(await connection.StartAsync());

        await Memory.AssertStableAsync(output, async () =>
        {
            var receiver = new TextReceiver();
            connection.Client.Attach(receiver);
            using (connection.OnConnected(() => { }))
            using (connection.OnStateChanged(_ => { }))
            using (connection.OnRefused(_ => { }))
            {
                var group = Guid.NewGuid().ToString();
                await connection.Client.JoinGroupsAsync(group);
                await connection.Notifier.ToGroups(group).NotifyAndWaitAsync(t => t.Text(group));
                await connection.Client.QuitGroupsAsync(group);
            }
            connection.Client.Detach(receiver);
        }, 200, 100);
    }

    [Fact]
    public async Task Messages_leave_nothing()
    {
        await using var server = await StartAsync();
        var connection = EndPointOf(server, HubLocation.Remote).Connect<ITestContract>();
        Assert.True(await connection.StartAsync());

        await Memory.AssertStableAsync(output, async () =>
        {
            for (var i = 0; i < 50; i++)
                await connection.Notifier.ToAll().NotifyAsync(t => t.Text("x"));
            await connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("y"));
        }, 40, 500);
    }

    [Fact]
    public async Task Screens_that_monitor_come_and_go()
    {
        await using var server = await StartAsync();
        var endPoint = EndPointOf(server, HubLocation.Local);

        await Memory.AssertStableAsync(output, async () =>
        {
            var screen = endPoint.Connect<IProximityMonitoring>();
            Assert.True(await screen.StartAsync());
            await screen.Notifier.ToAll().NotifyAndWaitAsync(m => m.List());
            await screen.StopAsync();
        }, 60, 1000);
    }

    /// <summary>The server remembers a disconnection for five minutes, hence a few bytes.</summary>
    [Fact]
    public async Task Users_who_are_disconnected()
    {
        await using var server = await StartAsync();
        var endPoint = EndPointOf(server, HubLocation.Remote);
        var management = EndPointOf(server, HubLocation.Local).Connect<IProximityManagement>();
        Assert.True(await management.StartAsync());

        await Memory.AssertNoMoreThanSignalRAsync(output, async () =>
        {
            var user = Guid.NewGuid().ToString();
            var connection = endPoint.Connect<ITestContract>(o => o.Headers["username"] = user);
            Assert.True(await connection.StartAsync());
            await management.Notifier.ToUsers(user).NotifyAndWaitAsync(m => m.Disconnect());
            await connection.StopAsync();
        }, () => AloneAsync(server), 60, 2000);
    }

    [Fact]
    public async Task Starts_that_fail()
    {
        await using var server = await TestServer.StartAsync(_ => { });
        var endPoint = EndPointOf(server, HubLocation.Remote);

        await Memory.AssertNoMoreThanSignalRAsync(output, () => TenAsync(async () => Assert.False(await endPoint.Connect<ITestContract>().StartAsync())), () => TenAsync(async () =>
        {
            await using var alone = new HubConnectionBuilder().WithUrl($"{server.Url}/plain").Build();
            // As many attempts as ours.
            for (var i = 0; i < 3; i++)
                await Assert.ThrowsAnyAsync<HttpRequestException>(() => alone.StartAsync());
        }), 10, 20_000);

        // Together: each one takes long and leaves little.
        static Task TenAsync(Func<Task> start) => Task.WhenAll(Enumerable.Range(0, 10).Select(_ => start()));
    }

    /// <summary>A connection of SignalR alone also keeps something of each cut: ours must not keep more.</summary>
    [Fact]
    public async Task A_connection_cut_again_and_again_keeps_no_more_than_SignalR_alone()
    {
        await using var server = await StartAsync();
        var management = EndPointOf(server, HubLocation.Local).Connect<IProximityManagement>();
        Assert.True(await management.StartAsync());
        async Task<double> MeasureAsync(Func<Func<Task>, int, Task<double>> measure, Func<string?> id, Func<string, Task> cut)
        {
            return await measure(async () =>
            {
                var before = id();
                await cut(before!);
                await Eventually.TrueAsync(() => id() is { } now && now != before);
            }, 30);
        }

        await using var alone = new HubConnectionBuilder().WithUrl($"{server.Url}/plain").WithAutomaticReconnect([TimeSpan.Zero, TimeSpan.FromMilliseconds(100)]).Build();
        await alone.StartAsync();
        var reference = await MeasureAsync(Memory.UsualAsync, () => alone.State == HubConnectionState.Connected ? alone.ConnectionId : null, _ => alone.SendAsync("Cut"));
        await alone.StopAsync();
        var ours = EndPointOf(server, HubLocation.Remote).Connect<ITestContract>();
        Assert.True(await ours.StartAsync());
        var growth = await MeasureAsync(Memory.GrowthAsync, () => ours.State == HubConnectionState.Connected ? ours.ConnectionId : null,
            id => management.Notifier.ToClients(id).NotifyAndWaitAsync(m => m.Disconnect()));

        output.WriteLine($"{growth:F0} bytes per cut, {reference:F0} for SignalR alone");
        Assert.True(growth <= reference + 1500, $"Each cut leaves {growth:F0} bytes, {reference:F0} for SignalR alone.");
        await ours.StopAsync();
    }

    /// <summary>Too small for a measure of the memory: what the library keeps is counted instead.</summary>
    [Fact]
    public async Task Nothing_small_is_kept_either()
    {
        await using var server = await StartAsync();
        object Service(string name) => server.Services.GetRequiredService(typeof(IProximityHubBuilder).Assembly.GetTypes().Single(t => t.Name == name));
        static int Count(object owner, string field) =>
            ((System.Collections.ICollection)owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!).Count;
        var local = Service("LocalConnections");
        var before = Count(local, "_open");
        var connections = Enumerable.Range(0, 20).Select(_ => EndPointOf(server, HubLocation.Local).Connect<ITestContract>()).ToArray();
        foreach (var connection in connections) Assert.True(await connection.StartAsync());
        Assert.Equal(before + 20, Count(local, "_open"));

        foreach (var connection in connections) await connection.StopAsync();
        await Eventually.TrueAsync(() => Count(local, "_open") == before, "The server keeps local connections that are over.");
    }

    /// <summary>A handler added by each start would also run once per start.</summary>
    [Fact]
    public async Task What_a_start_adds_ends_with_it()
    {
        await using var server = await StartAsync();
        var connection = EndPointOf(server, HubLocation.Remote).Connect<ITestContract>();
        var inner = typeof(HubConnection);
        var hub = connection.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Select(f => f.GetValue(connection)).OfType<HubConnection>().Single();
        int Handlers() => new[] { "Closed", "Reconnecting", "Reconnected" }
            .Sum(e => (inner.GetField(e, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(hub) as Delegate)?.GetInvocationList().Length ?? 0);
        var before = Handlers();
        Assert.NotEqual(0, before);

        for (var i = 0; i < 10; i++)
        {
            Assert.True(await connection.StartAsync());
            await connection.StopAsync();
        }
        Assert.Equal(before, Handlers());
    }

    /// <summary>The same for a page, in Node.</summary>
    [Fact]
    public async Task Pages_that_come_and_go()
    {
        await using var server = await StartAsync();
        var script = Path.Combine(Repository.PathOf("InteropDirectory"), "out", "memory.mjs");
        Assert.True(File.Exists(script), $"{script} is missing: run 'npm ci' then 'npm test' in tests/interop first.");
        using var node = Process.Start(new ProcessStartInfo("node", ["--expose-gc", script, server.Url, $"{40 * Memory.Scale}"]) { RedirectStandardOutput = true })!;

        // SignalR also writes its logs there.
        var lines = (await node.StandardOutput.ReadToEndAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => l.StartsWith('=')).Select(l => l[1..]).ToArray();
        await node.WaitForExitAsync();

        Assert.Equal(0, node.ExitCode);
        var growth = lines.Select(l => l.Split(' ')).ToDictionary(l => l[0], l => double.Parse(l[1], CultureInfo.InvariantCulture));
        output.WriteLine(string.Join(", ", lines));
        Assert.True(growth["leak"] >= 1000, "A leak made on purpose is not seen.");
        Assert.True(growth["connections"] <= Math.Max(0, growth["alone"]) + 1500, "Connections of a page leave something behind.");
        Assert.True(growth["subscriptions"] <= 200, "Subscriptions, groups and messages of a page leave something behind.");
    }
}
