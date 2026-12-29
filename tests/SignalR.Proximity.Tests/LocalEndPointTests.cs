using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>What is specific to the local end point. Everything else is tested by the suites that run on both locations.</summary>
public class LocalEndPointTests
{
    [Fact]
    public async Task The_program_and_its_remote_clients_talk_to_each_other()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(),
            s => IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint()));
        var local = server.Services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>();
        Assert.True(await local.StartAsync());
        var remote = await server.ConnectAsync<ITestContract>();
        await using var node = await NodeClient.StartAsync(server.Url);
        // The same class on both sides.
        var (atServer, atClient) = (new TextReceiver(), new TextReceiver());
        local.Client.Attach(atServer);
        remote.Client.Attach(atClient);

        await local.Notifier.ToOthers().NotifyAndWaitAsync(t => t.Text("from the server"));
        await Eventually.TrueAsync(() => atClient.Received.Length == 1 && node.Received.Length == 1);
        await remote.Notifier.ToOthers().NotifyAndWaitAsync(t => t.Text("from .NET"));
        await Eventually.TrueAsync(() => atServer.Received.Length == 1 && node.Received.Length == 2);
        await node.RunAsync("send", "Text", "from TypeScript");
        await Eventually.TrueAsync(() => atServer.Received.Length == 2 && atClient.Received.Length == 2);

        Assert.Equal(["from .NET", "from TypeScript"], atServer.Received);
        Assert.Equal(["from the server", "from TypeScript"], atClient.Received);
        await local.StopAsync();
    }

    [Fact]
    public async Task The_program_is_trusted_and_remote_clients_are_not()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.ReceiveOnly().UseGroupPolicy(_ => false)),
            s => IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint()));
        var local = server.Services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>();
        await local.StartAsync();
        var remote = await server.ConnectAsync<ITestContract>();
        var (atServer, atClient) = (new TextReceiver(), new TextReceiver());
        local.Client.Attach(atServer);
        remote.Client.Attach(atClient);

        await local.Client.JoinGroupsAsync("g");
        await Assert.ThrowsAsync<HubException>(() => remote.Client.JoinGroupsAsync("g"));
        await Assert.ThrowsAsync<HubException>(() => remote.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("forged")));
        await local.Notifier.ToGroups("g").NotifyAndWaitAsync(t => t.Text("group"));
        await Eventually.TrueAsync(() => atServer.Received.Length == 1);
        await local.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("all"));

        await Eventually.TrueAsync(() => atServer.Received.Length == 2 && atClient.Received.Length == 1);
        Assert.Equal(["group", "all"], atServer.Received);
        Assert.Equal(["all"], atClient.Received);
        await local.StopAsync();
    }

    [Fact]
    public async Task A_custom_hub_sees_the_local_connection_come_and_go()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<CustomHub, ITestContract>(), s => s.AddSingleton<Visits>(), HubLocation.Local);
        var visits = server.Services.GetRequiredService<Visits>();

        var connection = await server.ConnectAsync<ITestContract>("alice");
        var receiver = new TextReceiver();
        connection.Client.Attach(receiver);
        await connection.Notifier.ToUsers("alice").NotifyAndWaitAsync(t => t.Text("x"));
        await Eventually.TrueAsync(() => receiver.Received.Length == 1);
        var id = connection.ConnectionId;
        await connection.StopAsync();
        await Eventually.TrueAsync(() => visits.Count == 2);

        Assert.Equal([$"+{id}", $"-{id}"], visits);
    }

    [Fact]
    public async Task A_pattern_without_slash_is_reachable()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.UsePatternProvider((_, _) => "chat")), location: HubLocation.Local);

        await server.ConnectAsync<ITestContract>().WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task A_contract_without_hub_is_refused_at_once()
    {
        await using var server = await TestServer.StartAsync(_ => { }, location: HubLocation.Local);

        var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => server.ConnectAsync<ITestContract>());

        Assert.Contains("MapProximity<ITestContract>()", error.Message);
    }

    [Fact]
    public void Forgetting_the_services_of_the_hub_says_what_to_add()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSignalR();
        // The other AddProximity, which only adds the end point.
        IServiceCollectionExtensions.AddProximity(builder.Services, (_, p) => p.AddLocalEndPoint());
        using var app = (IDisposable)builder.Build();

        var error = Assert.Throws<InvalidOperationException>(() => ((WebApplication)app).MapProximity<ITestContract>());

        Assert.Contains("MapProximity<ITestContract>()", error.Message);
        Assert.Contains("services.AddProximity(), without argument", error.Message);
    }

    [Fact]
    public async Task Two_hubs_for_a_contract_are_told_apart_by_their_pattern()
    {
        await using var server = await TestServer.StartAsync(e =>
        {
            e.MapProximity<ITestContract>(p => p.UsePatternProvider((_, _) => "/one"));
            e.MapProximity<CustomHub, ITestContract>(p => p.UsePatternProvider((_, _) => "/two"));
        }, s =>
        {
            s.AddSingleton<Visits>();
            IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint().AddLocalEndPoint("two", b => b.UsePatternProvider((_, _) => "/two")));
        });
        var endPoints = server.Services.GetRequiredService<IProximityEndPointProvider>();

        var ambiguous = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => endPoints.Get().Connect<ITestContract>().StartAsync());
        var two = endPoints.Get("two").Connect<ITestContract>();
        await two.StartAsync();

        Assert.Contains("/one, /two", ambiguous.Message);
        await Eventually.TrueAsync(() => server.Services.GetRequiredService<Visits>().Count == 1);
        await two.StopAsync();
    }

    [Fact]
    public async Task The_program_stops_without_waiting_for_its_own_connections()
    {
        var server = await TestServer.StartAsync(e => e.MapProximity<CustomHub, ITestContract>(), s => s.AddSingleton<Visits>(), HubLocation.Local);
        var visits = server.Services.GetRequiredService<Visits>();
        var connection = server.Services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>();
        await connection.StartAsync();

        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));

        // Already done, since the program waited for it.
        Assert.Equal(2, visits.Count);
        await Eventually.TrueAsync(() => connection.ConnectionId == null);
    }

    private sealed class Visits : ConcurrentQueue<string>;

    private sealed class CustomHub(Visits visits) : ProximityHub<ITestContract>
    {
        public override Task OnConnectedAsync()
        {
            visits.Enqueue("+" + Context.ConnectionId);
            return base.OnConnectedAsync();
        }

        public override Task OnDisconnectedAsync(Exception? exception)
        {
            visits.Enqueue("-" + Context.ConnectionId);
            return base.OnDisconnectedAsync(exception);
        }
    }
}
