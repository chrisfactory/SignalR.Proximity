using Microsoft.AspNetCore.Builder;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>A page reaches the same targets as .NET: the cases of <see cref="ScopeTests"/>.</summary>
public class TypeScriptScopeTests
{
    [Theory]
    [InlineData("toAll", "", "node,bob,carol")]
    [InlineData("toAllExcept", "#bob", "node,carol")]
    [InlineData("toOthers", "", "bob,carol")]
    [InlineData("toUsers", "bob", "bob")]
    [InlineData("toUsers", "bob,carol", "bob,carol")]
    [InlineData("toGroups", "g1", "node,bob")]
    [InlineData("toGroups", "g1,g2", "node,bob,carol")]
    [InlineData("toGroupExcept", "g1,#bob", "node")]
    [InlineData("toOthersInGroup", "g1", "bob")]
    [InlineData("toClients", "#bob,#carol", "bob,carol")]
    public async Task A_page_reaches_only_its_targets(string method, string arguments, string expected)
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        await using var node = await NodeClient.StartAsync(server.Url);
        var names = new[] { "bob", "carol" };
        var connections = new Dictionary<string, IConnection<ITestContract>>();
        var receivers = names.ToDictionary(n => n, _ => new TextReceiver());
        foreach (var name in names)
        {
            connections[name] = await server.ConnectAsync<ITestContract>(name);
            connections[name].Client.Attach(receivers[name]);
        }
        await node.GetAsync("join", "g1");
        await connections["bob"].Client.JoinGroupsAsync("g1");
        await connections["carol"].Client.JoinGroupsAsync("g2");
        var targets = arguments.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(a => a[0] == '#' ? connections[a[1..]].ConnectionId! : a).ToArray();

        await node.GetAsync("sendTo", method, targets, "Text", "x");

        string[] Reached() => [.. names.Where(n => receivers[n].Received.Length > 0).Concat(node.Received.Length > 0 ? ["node"] : []).Order()];
        var all = expected.Split(',').Order();
        await Eventually.TrueAsync(() => Reached().SequenceEqual(all));
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(all, Reached());
        Assert.All(receivers.Values, r => Assert.True(r.Received.Length <= 1));
    }

    [Theory]
    [InlineData("/hub", "http://localhost/base/hub?username=a%20b")]
    [InlineData("/hub?tenant=1", "http://localhost/base/hub?tenant=1&username=a%20b")]
    public async Task The_name_of_the_user_is_added_to_the_address(string path, string expected)
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        await using var node = await NodeClient.StartAsync(server.Url);

        Assert.Equal(expected, await node.GetAsync("urlOf", path));
        Assert.True((await node.RunAsync("keepConnectedFor", 0)).TryGetProperty("error", out var error));
        Assert.Contains("RangeError", error.GetString());
    }
}
