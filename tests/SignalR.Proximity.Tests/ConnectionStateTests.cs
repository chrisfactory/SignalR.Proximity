using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR.Client;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>What the application knows of its connection, whether the hub is remote or local.</summary>
public abstract class ConnectionStateTests(HubLocation location)
{
    private readonly ConcurrentQueue<HubConnectionState> _states = new();
    private int _connected;

    [Fact]
    public async Task The_application_follows_its_connection()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(), location: location);
        var connection = server.Connect<ITestContract>();
        connection.OnStateChanged(_states.Enqueue);
        connection.OnConnected(() => { Interlocked.Increment(ref _connected); });
        Assert.Equal(HubConnectionState.Disconnected, connection.State);

        Assert.True(await connection.StartAsync());
        Assert.True(await connection.StartAsync()); // already started: nothing new
        Assert.Equal(HubConnectionState.Connected, connection.State);
        await connection.StopAsync();
        Assert.Equal(HubConnectionState.Disconnected, connection.State);
        Assert.True(await connection.StartAsync());

        await Eventually.TrueAsync(() => _states.Count == 5 && _connected == 2);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal([HubConnectionState.Connecting, HubConnectionState.Connected, HubConnectionState.Disconnected, HubConnectionState.Connecting, HubConnectionState.Connected], _states);
        Assert.Equal(2, _connected);
    }

    [Fact]
    public async Task A_subscriber_that_fails_or_leaves_changes_nothing_for_the_others()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(), location: location);
        var connection = server.Connect<ITestContract>();
        var (errors, left) = (new ConcurrentQueue<Exception>(), 0);
        connection.OnConnected(() => throw new InvalidOperationException("now"));
        connection.OnConnected(async () => { await Task.Yield(); throw new InvalidOperationException("later"); });
        connection.OnConnected(() => { Interlocked.Increment(ref left); }).Dispose();
        connection.OnConnected(() => { Interlocked.Increment(ref _connected); });

        Assert.True(await connection.StartAsync(config => config.Notifier.SetLogger(errors.Enqueue)));

        await Eventually.TrueAsync(() => errors.Count == 2 && _connected == 1);
        Assert.Equal(["later", "now"], errors.Select(e => e.InnerException!.Message).Order());
        Assert.Equal(0, left);
        await connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("still there"));
    }
}

public class LocalConnectionStateTests() : ConnectionStateTests(HubLocation.Local);

public class RemoteConnectionStateTests() : ConnectionStateTests(HubLocation.Remote)
{
    [Fact]
    public async Task Stopping_ends_a_start_that_is_still_trying()
    {
        var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        var connection = server.Connect<ITestContract>(configure: b => b.UseRetryPolicy([.. Enumerable.Repeat(TimeSpan.FromMinutes(1), 5)]));
        await server.DisposeAsync();
        var start = connection.StartAsync();
        await Eventually.TrueAsync(() => connection.State == HubConnectionState.Connecting);
        await Task.Delay(Eventually.Quiet);

        await connection.StopAsync();

        Assert.False(await start.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(HubConnectionState.Disconnected, connection.State);
    }
}
