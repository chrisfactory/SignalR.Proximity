using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>A page that stays connected while the server comes and goes, always at the same address.</summary>
public class KeepConnectedTests
{
    private readonly string _address = FreeAddress();
    private readonly Visits _visits = new();

    private Task<TestServer> StartServerAsync(bool withHub = true) =>
        TestServer.StartAsync(e => { if (withHub) e.MapProximity<ITestContract>(); }, s => s.AddSingleton<IUserIdProvider>(_visits), address: _address);

    private static async Task ReceivesAsync(TestServer server, NodeClient node)
    {
        var before = node.Received.Length;
        await (await server.ConnectAsync<ITestContract>()).Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("x"));
        await Eventually.TrueAsync(() => node.Received.Length > before);
    }

    [Fact]
    public async Task A_page_comes_back_when_the_server_does()
    {
        var server = await StartServerAsync();
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true);
        await node.GetAsync("started");
        await ReceivesAsync(server, node);
        await server.DisposeAsync();

        // More than ten attempts, when the default rule gives up after four.
        await Task.Delay(1500);
        Assert.Equal("Reconnecting", await node.GetAsync("state"));

        await using var next = await StartServerAsync();
        await Eventually.TrueAsync(() => _visits.OfNode == 2);
        await ReceivesAsync(next, node);
        // A message sent to all may come just before the page is ready, and tells it.
        await Eventually.TrueAsync(() => node.States.Length == 4 && node.Errors.Count(e => e.Contains("careless later")) == 2);
        Assert.Equal(["Connecting", "Connected", "Reconnecting", "Connected"], node.States);
        Assert.Equal(["Connected", "Connected"], node.Named("connected").Select(e => e.GetProperty("state").GetString()));
        Assert.Empty(node.Named("unwanted"));
        Assert.Equal(2, node.Errors.Count(e => e.Contains("careless subscriber")));
        Assert.Equal(2, node.Errors.Count(e => e.Contains("careless later")));
    }

    [Fact]
    public async Task A_page_that_starts_before_the_server_ends_up_connected()
    {
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true);
        await Task.Delay(1000);

        await using var server = await StartServerAsync();

        await node.GetAsync("started");
        await ReceivesAsync(server, node);
    }

    [Fact]
    public async Task Stopping_ends_the_attempts()
    {
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true);
        await Task.Delay(300);

        await node.GetAsync("stop");

        Assert.Contains("stopped while it was starting", (await node.RunAsync("started")).GetProperty("error").GetString());
        await using var server = await StartServerAsync();
        await Task.Delay(1000);
        Assert.Equal(0, _visits.OfNode);
        Assert.Equal(["Connecting", "Disconnected"], node.States);
        Assert.Equal("Disconnected", await node.GetAsync("state"));
    }

    [Fact]
    public async Task A_refusal_ends_the_attempts_and_is_an_error()
    {
        await using var server = await StartServerAsync(withHub: false);
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true);

        Assert.Contains("'404'", (await node.RunAsync("started")).GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_hub_missing_after_a_cut_is_logged_once_and_the_page_comes_back()
    {
        var server = await StartServerAsync();
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true);
        await node.GetAsync("started");
        await server.DisposeAsync();

        // What a proxy answers while the server is being replaced.
        var absent = await StartServerAsync(withHub: false);
        await Eventually.TrueAsync(() => node.Errors.Any(e => e.Contains("The server does not find the hub: proximity.tests.contracts.itestcontract")));
        await Task.Delay(500);
        await absent.DisposeAsync();
        await using var next = await StartServerAsync();

        await Eventually.TrueAsync(() => _visits.OfNode == 2);
        await ReceivesAsync(next, node);
        Assert.Single(node.Errors, e => e.Contains("The server does not find the hub"));
    }

    [Fact]
    public async Task A_page_can_restart_as_soon_as_a_start_has_failed()
    {
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true);
        await node.GetAsync("restartWhenDisconnected");
        await using (await StartServerAsync(withHub: false))
            await Eventually.TrueAsync(() => node.States.Contains("Disconnected"));

        // The restart is refused too, on its own account: it is a new attempt.
        await Eventually.TrueAsync(() => node.States.Count(s => s == "Connecting") == 2);
    }

    [Fact]
    public async Task A_page_that_stops_then_starts_without_waiting_is_connected()
    {
        await using var server = await StartServerAsync();
        await using var node = await NodeClient.StartAsync(_address);

        await node.GetAsync("stopThenStart");
        await Task.Delay(Eventually.Quiet);
        Assert.Equal("Connected", await node.GetAsync("state"));
        await ReceivesAsync(server, node);

        // The last call wins, both ways.
        await node.GetAsync("stop");
        await node.GetAsync("startThenStop");
        await Task.Delay(Eventually.Quiet);
        Assert.Equal("Disconnected", await node.GetAsync("state"));
        await node.GetAsync("start");
        await ReceivesAsync(server, node);
    }

    [Fact]
    public async Task A_page_that_stops_then_starts_before_the_server_ends_up_connected()
    {
        await using var node = await NodeClient.StartAsync(_address, keepConnected: true);
        var restarted = node.RunAsync("stopThenStart");
        await Task.Delay(500);

        await using var server = await StartServerAsync();

        Assert.False((await restarted).TryGetProperty("error", out var error), error.ToString());
        await ReceivesAsync(server, node);
    }

    internal static string FreeAddress()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return $"http://{listener.LocalEndpoint}";
    }

    private sealed class Visits : IUserIdProvider
    {
        private int _ofNode;
        public int OfNode => _ofNode;

        public string? GetUserId(HubConnectionContext connection)
        {
            if (connection.GetHttpContext()!.Request.Query["username"] == "node") Interlocked.Increment(ref _ofNode);
            return null;
        }
    }
}
