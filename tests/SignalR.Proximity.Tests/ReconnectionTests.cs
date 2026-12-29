using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>What a client gets back when the network is cut under it.</summary>
public class ReconnectionTests
{
    private readonly Network _network = new();
    private readonly ConcurrentQueue<Exception> _errors = new();
    private volatile string? _refused;

    private Task<TestServer> StartAsync() => TestServer.StartAsync(
        e => e.MapProximity<ITestContract>(p => p.UseGroupPolicy(r => r.Group != _refused)),
        s => s.AddSingleton<IUserIdProvider>(_network));

    private async Task<(IConnection<ITestContract> Connection, TextReceiver Receiver)> ConnectAsync(TestServer server, TimeSpan delay = default)
    {
        var connection = await server.ConnectAsync<ITestContract>(configure: b => b.UseRetryPolicy([.. Enumerable.Repeat(delay, 20)]));
        await connection.StartAsync(config => config.Notifier.SetLogger(_errors.Enqueue));
        var receiver = new TextReceiver();
        connection.Client.Attach(receiver);
        return (connection, receiver);
    }

    private async Task CutAsync(IConnection<ITestContract> connection)
    {
        var id = connection.ConnectionId!;
        _network.Cut(id);
        await Eventually.TrueAsync(() => connection.ConnectionId is { } now && now != id, "The connection did not come back.");
    }

    /// <summary>The groups are joined in the background: sends to them until something arrives.</summary>
    private static Task ReceivesAsync(IConnection<ITestContract> sender, TextReceiver receiver, string group) => Eventually.TrueAsync(() =>
    {
        _ = sender.Notifier.ToGroups(group).NotifyAsync(t => t.Text(group));
        return receiver.Received.Contains(group);
    }, $"Nothing arrives from the group {group}.");

    [Fact]
    public async Task Groups_are_joined_again_after_each_cut()
    {
        await using var server = await StartAsync();
        var (connection, receiver) = await ConnectAsync(server);
        var sender = await server.ConnectAsync<ITestContract>();
        await connection.Client.JoinGroupsAsync("a", "b");
        await connection.Client.JoinGroupsAsync("c", "left");
        await connection.Client.QuitGroupsAsync("left");

        for (var i = 0; i < 3; i++)
        {
            await CutAsync(connection);
            receiver.Clear();
            foreach (var group in new[] { "a", "b", "c" })
                await ReceivesAsync(sender, receiver, group);
        }

        await sender.Notifier.ToGroups("left").NotifyAndWaitAsync(t => t.Text("left"));
        await Task.Delay(Eventually.Quiet);
        Assert.DoesNotContain("left", receiver.Received);
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task A_group_now_refused_goes_to_the_logger_and_the_others_are_joined()
    {
        await using var server = await StartAsync();
        var (connection, receiver) = await ConnectAsync(server);
        var sender = await server.ConnectAsync<ITestContract>();
        await connection.Client.JoinGroupsAsync("a", "b", "c");

        _refused = "b";
        await CutAsync(connection);

        await ReceivesAsync(sender, receiver, "a");
        await ReceivesAsync(sender, receiver, "c");
        await Eventually.TrueAsync(() => _errors.Count == 1);
        Assert.Contains("'b'", _errors.Single().Message);
        Assert.IsType<HubException>(_errors.Single().InnerException);
        await sender.Notifier.ToGroups("b").NotifyAndWaitAsync(t => t.Text("b"));
        await Task.Delay(Eventually.Quiet);
        Assert.DoesNotContain("b", receiver.Received);
    }

    [Fact]
    public async Task A_group_quitted_or_refused_during_the_cut_does_not_come_back()
    {
        await using var server = await StartAsync();
        var (connection, receiver) = await ConnectAsync(server, TimeSpan.FromSeconds(1));
        var sender = await server.ConnectAsync<ITestContract>();
        await connection.Client.JoinGroupsAsync("stays", "left");
        _refused = "never";
        await Assert.ThrowsAsync<HubException>(() => connection.Client.JoinGroupsAsync("never"));
        _refused = null;

        var id = connection.ConnectionId!;
        _network.Cut(id);
        await Eventually.TrueAsync(() => connection.ConnectionId != id);
        // The caller knows that the server has not heard it.
        await Assert.ThrowsAnyAsync<Exception>(() => connection.Client.QuitGroupsAsync("left"));

        await ReceivesAsync(sender, receiver, "stays");
        foreach (var group in new[] { "left", "never" })
            await sender.Notifier.ToGroups(group).NotifyAndWaitAsync(t => t.Text(group));
        await Task.Delay(Eventually.Quiet);
        Assert.DoesNotContain("left", receiver.Received);
        Assert.DoesNotContain("never", receiver.Received);
    }

    [Fact]
    public async Task The_application_is_told_each_time_the_connection_is_ready_groups_included()
    {
        await using var server = await StartAsync();
        var (connection, receiver) = await ConnectAsync(server);
        await connection.Client.JoinGroupsAsync("g");
        var states = new ConcurrentQueue<HubConnectionState>();
        connection.OnStateChanged(states.Enqueue);
        connection.OnConnected(() => connection.Notifier.ToGroups("g").NotifyAndWaitAsync(t => t.Text("sent to my group")));

        await CutAsync(connection);
        await Eventually.TrueAsync(() => receiver.Received.Length == 1);
        await CutAsync(connection);
        await Eventually.TrueAsync(() => receiver.Received.Length == 2);

        Assert.Equal(HubConnectionState.Connected, connection.State);
        Assert.Equal([HubConnectionState.Reconnecting, HubConnectionState.Connected, HubConnectionState.Reconnecting, HubConnectionState.Connected], states);
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task A_connection_started_anew_has_no_group_even_after_a_cut()
    {
        await using var server = await StartAsync();
        var (connection, receiver) = await ConnectAsync(server);
        var sender = await server.ConnectAsync<ITestContract>();
        await connection.Client.JoinGroupsAsync("before");
        await connection.StopAsync();
        Assert.True(await connection.StartAsync());
        await connection.Client.JoinGroupsAsync("after");

        await CutAsync(connection);

        await ReceivesAsync(sender, receiver, "after");
        await sender.Notifier.ToGroups("before").NotifyAndWaitAsync(t => t.Text("before"));
        await Task.Delay(Eventually.Quiet);
        Assert.DoesNotContain("before", receiver.Received);
    }

    /// <summary>Knows the request behind each connection, and can cut it as a failing network does.</summary>
    private sealed class Network : IUserIdProvider
    {
        private readonly ConcurrentDictionary<string, HttpContext> _requests = new();

        public string? GetUserId(HubConnectionContext connection)
        {
            _requests[connection.ConnectionId] = connection.GetHttpContext()!;
            return null;
        }

        public void Cut(string connectionId) => _requests[connectionId].Abort();
    }
}
