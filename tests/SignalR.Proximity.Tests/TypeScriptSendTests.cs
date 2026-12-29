using Microsoft.AspNetCore.Builder;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>How a page sends, and where its errors go: the rules of <see cref="NotifyTests"/>.</summary>
public class TypeScriptSendTests
{
    private const string NotSent = "A notification of proximity.tests.contracts.itestcontract could not be sent.";

    private static Task<TestServer> StartAsync() => TestServer.StartAsync(e => e.MapProximity<ITestContract>());

    [Fact]
    public async Task Everything_leaves_in_order_even_when_the_connection_stops_at_once()
    {
        await using var server = await StartAsync();
        await using var node = await NodeClient.StartAsync(server.Url);
        var receiver = new TextReceiver();
        (await server.ConnectAsync<ITestContract>()).Client.Attach(receiver);

        await node.GetAsync("burst", 1000);

        await Eventually.TrueAsync(() => receiver.Received.Length == 1000);
        Assert.Equal(Enumerable.Range(0, 1000).Select(i => $"{i}"), receiver.Received);
    }

    [Fact]
    public async Task An_object_changed_after_the_call_leaves_as_it_was()
    {
        await using var server = await StartAsync();
        await using var node = await NodeClient.StartAsync(server.Url);

        await node.GetAsync("sendThenChange");

        await Eventually.TrueAsync(() => node.Read.Length == 1);
        Assert.Equal(["read/InProgress"], node.Read);
    }

    [Theory]
    [InlineData("")]
    [InlineData("function")]
    [InlineData("logger")]
    public async Task An_error_goes_to_whoever_awaits_it_or_to_the_logger(string logger)
    {
        await using var server = await StartAsync();
        await using var node = await NodeClient.StartAsync(server.Url, logger: logger);
        string[] Logged() => logger == "" ? node.Errors : [.. node.Named("logged").Select(e => e.GetProperty("message").GetString()!)];
        await node.GetAsync("stop");

        // Awaited: an exception, and nothing in the logger.
        Assert.True((await node.RunAsync("send", "Text", "x")).TryGetProperty("error", out _));
        Assert.True((await node.RunAsync("send", "Over", "a", 1, 2)).TryGetProperty("error", out _));
        Assert.True((await node.RunAsync("join", "a")).TryGetProperty("error", out _));
        await Task.Delay(Eventually.Quiet);
        Assert.DoesNotContain(Logged(), m => m.Contains("could not"));

        // Not awaited: the reverse. An unhandled rejection would stop Node.
        await node.GetAsync("forget", "x");
        await node.GetAsync("forgetGroups");
        await Eventually.TrueAsync(() => Logged().Count(m => m.Contains("could not")) == 2);
        Assert.Single(Logged(), m => m.StartsWith(NotSent));
        Assert.Single(Logged(), m => m.StartsWith("The connection of proximity.tests.contracts.itestcontract could not join its groups."));
    }

    [Fact]
    public async Task A_logger_of_SignalR_receives_everything()
    {
        await using var server = await StartAsync();
        await using var node = await NodeClient.StartAsync(server.Url, logger: "logger");

        Assert.Contains(node.Named("logged"), e => e.GetProperty("message").GetString()!.Contains("WebSocket connected"));
        // The error of the careless subscriber of the script.
        await Eventually.TrueAsync(() => node.Named("logged").Any(e =>
            e.GetProperty("level").GetInt32() == 4 && e.GetProperty("message").GetString()!.StartsWith("A subscriber of the connection of proximity.tests.contracts.itestcontract failed.")));
    }
}
