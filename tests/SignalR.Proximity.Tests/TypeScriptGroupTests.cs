using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>The groups of a page, before and after the network is cut under it: the rules of <see cref="ReconnectionTests"/>.</summary>
public class TypeScriptGroupTests
{
    private readonly Network _network = new();
    private volatile string? _refused;

    private Task<TestServer> StartAsync() => TestServer.StartAsync(
        e => e.MapProximity<ITestContract>(p => p.UseGroupPolicy(r => r.Group != _refused)),
        s => s.AddSingleton<IUserIdProvider>(_network));

    /// <summary>Ends once the page says that it is ready again.</summary>
    private async Task CutAsync(NodeClient node)
    {
        var before = node.Named("connected").Length;
        _network.Cut(await node.GetAsync("connectionId"));
        await Eventually.TrueAsync(() => node.Named("connected").Length > before);
    }

    /// <summary>The groups among these whose messages reach the page.</summary>
    private static async Task<string[]> ReachedAsync(TestServer server, NodeClient node, params string[] groups)
    {
        var before = node.Received.Length;
        var sender = await server.ConnectAsync<ITestContract>();
        foreach (var group in groups)
            await sender.Notifier.ToGroups(group).NotifyAndWaitAsync(t => t.Text(group));
        await sender.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("end"));
        string[] Texts() => [.. node.Received.Skip(before).Select(m => m.GetProperty("args")[0].GetString()!)];
        await Eventually.TrueAsync(() => Texts().Contains("end"));
        return Texts()[..^1];
    }

    [Fact]
    public async Task Groups_are_joined_quitted_and_joined_again_after_each_cut()
    {
        await using var server = await StartAsync();
        await using var node = await NodeClient.StartAsync(server.Url);
        await node.GetAsync("join", "a", "b", "left");
        await node.GetAsync("quit", "left");
        Assert.Equal(["a", "b"], await ReachedAsync(server, node, "a", "b", "left"));

        for (var i = 0; i < 3; i++)
        {
            await CutAsync(node);
            // At once: the page is told that it is ready after its groups.
            Assert.Equal(["a", "b"], await ReachedAsync(server, node, "a", "b", "left"));
        }
    }

    [Fact]
    public async Task A_refusal_is_an_error_and_joins_none()
    {
        await using var server = await StartAsync();
        await using var node = await NodeClient.StartAsync(server.Url);
        _refused = "never";

        Assert.True((await node.RunAsync("join", "a", "never")).TryGetProperty("error", out _));
        _refused = null;

        Assert.Empty(await ReachedAsync(server, node, "a", "never"));
        await CutAsync(node);
        Assert.Empty(await ReachedAsync(server, node, "a", "never"));
    }

    [Fact]
    public async Task A_group_now_refused_is_logged_and_the_others_are_joined()
    {
        await using var server = await StartAsync();
        await using var node = await NodeClient.StartAsync(server.Url);
        await node.GetAsync("join", "a", "b", "c");

        _refused = "b";
        await CutAsync(node);

        Assert.Equal(["a", "c"], await ReachedAsync(server, node, "a", "b", "c"));
        Assert.Single(node.Errors, e => e.Contains("could not join the group 'b' again"));
    }

    [Fact]
    public async Task A_page_that_starts_anew_has_no_group()
    {
        await using var server = await StartAsync();
        await using var node = await NodeClient.StartAsync(server.Url);
        await node.GetAsync("join", "before");
        await node.GetAsync("stop");
        await node.GetAsync("start");
        await node.GetAsync("join", "after");

        await CutAsync(node);

        Assert.Equal(["after"], await ReachedAsync(server, node, "before", "after"));
    }
}
