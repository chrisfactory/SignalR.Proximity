using Microsoft.AspNetCore.Builder;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>.NET server, .NET client and TypeScript client on the same generated contract.</summary>
public class InteropTests
{
    [Fact]
    public async Task Text_goes_from_dotnet_to_typescript()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        await using var node = await NodeClient.StartAsync(server.Url);
        var dotnet = await server.ConnectAsync<ITestContract>();

        await dotnet.Notifier.ToAll().NotifyAndWaitAsync(t => t.TwoTexts("é", "b"));

        await Eventually.TrueAsync(() => node.Received.Length > 0);
        var message = Assert.Single(node.Received);
        Assert.Equal("TwoTexts", message.GetProperty("method").GetString());
        Assert.Equal(["é", "b"], message.GetProperty("args").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public async Task Text_goes_from_typescript_to_dotnet()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        await using var node = await NodeClient.StartAsync(server.Url);
        var dotnet = await server.ConnectAsync<ITestContract>();
        var receiver = new TextReceiver();
        dotnet.Client.Attach(receiver);

        var result = await node.RunAsync("send", "Text", "hello");

        Assert.False(result.TryGetProperty("error", out var error), error.ToString());
        await Eventually.TrueAsync(() => receiver.Received.Length > 0);
        Assert.Equal(["hello"], receiver.Received);
    }

    [Fact]
    public async Task Every_signature_goes_both_ways()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        await using var node = await NodeClient.StartAsync(server.Url);
        var dotnet = await server.ConnectAsync<ITestContract>();
        var receiver = new TextReceiver();
        dotnet.Client.Attach(receiver);

        // Node sends to everyone, itself included: each call must come back to it, and reach .NET.
        foreach (var (method, args) in new (string, object?[])[]
        {
            ("Numbers", [3, true, 0.5]), ("Lists", [new[] { "a", "b" }, new[] { 1, 2 }, null]),
            ("Over", ["x"]), ("Over", ["x", 2]), ("Inherited", ["y"]),
        })
        {
            var result = await node.RunAsync("send", [method, .. args]);
            Assert.False(result.TryGetProperty("error", out var error), error.ToString());
        }

        await Eventually.TrueAsync(() => receiver.Received.Length == 5 && node.Received.Length == 5);
        Assert.Equal(["Numbers 3 True 0.5", "Lists a,b 1,2 null", "Over x", "Over x 2", "Inherited y"], receiver.Received);
        Assert.Equal(["Numbers", "Lists", "Over", "Over", "Inherited"], node.Received.Select(m => m.GetProperty("method").GetString()));
        Assert.Equal([3, 3, 1, 2, 1], node.Received.Select(m => m.GetProperty("args").GetArrayLength()));
    }

    [Theory]
    [InlineData("chat")]
    [InlineData("/chat")]
    public async Task A_hub_on_another_path_is_reachable(string path)
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.UsePatternProvider((_, _) => "/chat")));
        await using var node = await NodeClient.StartAsync(server.Url, path: path);

        await node.GetAsync("send", "Text", "hello");

        await Eventually.TrueAsync(() => node.Received.Length == 1);
    }

    [Fact]
    public async Task An_object_without_a_method_of_the_contract_is_refused()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        await using var node = await NodeClient.StartAsync(server.Url);

        var result = await node.RunAsync("attachIncomplete");

        Assert.Contains("no method 'Text'", result.GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_send_without_matching_overload_is_an_error()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        await using var node = await NodeClient.StartAsync(server.Url);

        var result = await node.RunAsync("send", "Over", "a", 1, 2);

        Assert.Contains("0 overloads of 'Over' take 3", result.GetProperty("error").GetString());
    }
}
