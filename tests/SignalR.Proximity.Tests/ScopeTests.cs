using Microsoft.AspNetCore.Builder;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>Every scope reaches the expected clients, and only them.</summary>
public abstract class ScopeTests(HubLocation location)
{
    public static TheoryData<string, string> Scopes => new()
    {
        { "All", "alice,bob,carol" },
        { "AllExcept", "alice,carol" },
        { "Group", "alice,bob" },
        { "Groups", "alice,bob,carol" },
        { "GroupExcept", "alice" },
        { "Client", "bob" },
        { "Clients", "bob,carol" },
        { "User", "bob" },
        { "Users", "bob,carol" },
        { "Others", "bob,carol" },
        { "OthersInGroup", "bob" },
    };

    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task Scope_reaches_only_its_targets(string scope, string expected)
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(), location: location);
        var alice = await server.ConnectAsync<ITestContract>("alice");
        var bob = await server.ConnectAsync<ITestContract>("bob");
        var carol = await server.ConnectAsync<ITestContract>("carol");
        var receivers = new Dictionary<string, TextReceiver>();
        foreach (var (name, connection) in new[] { ("alice", alice), ("bob", bob), ("carol", carol) })
            connection.Client.Attach(receivers[name] = new TextReceiver());
        await alice.Client.JoinGroupsAsync("g1");
        await bob.Client.JoinGroupsAsync("g1");
        await carol.Client.JoinGroupsAsync("g2");

        var n = alice.Notifier;
        var caller = scope switch
        {
            "All" => n.ToAll(),
            "AllExcept" => n.ToAllExcept(bob.ConnectionId!),
            "Group" => n.ToGroups("g1"),
            "Groups" => n.ToGroups("g1", "g2"),
            "GroupExcept" => n.ToGroupExcept("g1", bob.ConnectionId!),
            "Client" => n.ToClients(bob.ConnectionId!),
            "Clients" => n.ToClients(bob.ConnectionId!, carol.ConnectionId!),
            "User" => n.ToUsers("bob"),
            "Users" => n.ToUsers("bob", "carol"),
            "Others" => n.ToOthers(),
            "OthersInGroup" => n.ToOthersInGroup("g1"),
            _ => throw new ArgumentOutOfRangeException(nameof(scope)),
        };
        await caller.NotifyAndWaitAsync(t => t.TwoTexts("a", "b"));

        var targets = expected.Split(',');
        await Eventually.TrueAsync(() => targets.All(t => receivers[t].Received.Length > 0));
        await Task.Delay(Eventually.Quiet);
        foreach (var (name, receiver) in receivers)
            Assert.Equal(targets.Contains(name) ? ["a|b"] : [], receiver.Received);
    }

    [Fact]
    public async Task Leaving_a_group_stops_its_messages()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(), location: location);
        var alice = await server.ConnectAsync<ITestContract>();
        var receiver = new TextReceiver();
        alice.Client.Attach(receiver);
        await alice.Client.JoinGroupsAsync("g1");
        await alice.Client.QuitGroupsAsync("g1");

        await alice.Notifier.ToGroups("g1").NotifyAndWaitAsync(t => t.Text("no"));
        await Task.Delay(Eventually.Quiet);

        Assert.Empty(receiver.Received);
    }
}

public class RemoteScopeTests() : ScopeTests(HubLocation.Remote);

public class LocalScopeTests() : ScopeTests(HubLocation.Local);
