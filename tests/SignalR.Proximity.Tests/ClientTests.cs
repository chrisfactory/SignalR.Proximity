using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>The same tests run on a remote hub, then on a local one.</summary>
public abstract class ClientTests(HubLocation location)
{
    private Task<TestServer> StartAsync() => TestServer.StartAsync(e => e.MapProximity<ITestContract>(), location: location);

    [Fact]
    public async Task Awaited_sends_arrive_in_order()
    {
        await using var server = await StartAsync();
        var client = await server.ConnectAsync<ITestContract>();
        var receiver = new TextReceiver();
        client.Client.Attach(receiver);

        for (var i = 0; i < 2000; i++)
            await client.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text($"{i}"));
        await client.Notifier.ToAll().NotifyAndWaitAsync(t => { t.Text("a"); t.Text("b"); });

        await Eventually.TrueAsync(() => receiver.Received.Length == 2002);
        Assert.Equal([.. Enumerable.Range(0, 2000).Select(i => $"{i}"), "a", "b"], receiver.Received);
    }

    [Fact]
    public async Task A_send_that_cannot_leave_is_an_error()
    {
        await using var server = await StartAsync();
        var client = await server.ConnectAsync<ITestContract>();
        await client.StopAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("x")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.Client.JoinGroupsAsync("g"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.Client.QuitGroupsAsync("g"));
    }

    [Fact]
    public async Task A_send_refused_by_the_server_is_an_error()
    {
        await using var server = await StartAsync();
        var client = await server.ConnectAsync<ITestContract>();

        // A group without name cannot exist, wherever the hub is.
        await Assert.ThrowsAsync<HubException>(() => client.Client.JoinGroupsAsync("g", null!));
        await Assert.ThrowsAsync<HubException>(() => client.Notifier.ToGroups("g", null!).NotifyAndWaitAsync(t => t.Text("x")));
    }

    [Fact]
    public async Task Nothing_is_received_after_detaching()
    {
        await using var server = await StartAsync();
        var client = await server.ConnectAsync<ITestContract>();
        var (left, stays) = (new TextReceiver(), new TextReceiver());
        client.Client.Attach(left);
        client.Client.Attach(left);
        client.Client.Attach(stays);

        await client.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("1"));
        await Eventually.TrueAsync(() => stays.Received.Length == 1);
        client.Client.Dettach(left);
        client.Client.Dettach(left);
        await client.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("2"));
        await Eventually.TrueAsync(() => stays.Received.Length == 2);
        client.Client.Attach(left);
        await client.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("3"));
        await Eventually.TrueAsync(() => stays.Received.Length == 3 && left.Received.Length == 2);

        // Attached twice, received once.
        Assert.Equal(["1", "3"], left.Received);
    }
}

public class RemoteClientTests() : ClientTests(HubLocation.Remote)
{
    [Fact]
    public async Task A_receive_only_contract_reports_the_refusal()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.ReceiveOnly()));
        var client = await server.ConnectAsync<ITestContract>();

        await Assert.ThrowsAsync<HubException>(() => client.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("x")));
    }

    [Fact]
    public async Task The_typescript_client_detaches_too()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        await using var node = await NodeClient.StartAsync(server.Url);

        await node.RunAsync("attach");
        await node.RunAsync("send", "Text", "1");
        await Eventually.TrueAsync(() => node.Received.Length > 0);
        await node.RunAsync("detach");
        await node.RunAsync("send", "Text", "2");
        await Task.Delay(Eventually.Quiet);

        Assert.Equal("1", Assert.Single(node.Received).GetProperty("args")[0].GetString());
    }
}

public class LocalClientTests() : ClientTests(HubLocation.Local);
