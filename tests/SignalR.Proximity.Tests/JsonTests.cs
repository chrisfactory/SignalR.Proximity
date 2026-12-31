using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>The messages have the form of the generated TypeScript, whatever the JSON options of the application.</summary>
public class JsonTests
{
    private const string Expected = """{"fullName":"read","state":"InProgress","note":null,"total":3,"day":"2026-12-29"}""";
    private const string ExpectedLegacy = """{"FullName":"read","State":1,"Note":null,"Total":3,"Day":"2026-12-29"}""";

    private static readonly Step Step = new() { FullName = "read", State = State.InProgress, Total = 3, Day = new DateOnly(2026, 12, 29) };

    private static Task<TestServer> StartAsync() => TestServer.StartAsync(e =>
    {
        e.MapProximity<ITestContract>();
        e.MapProximity<ILegacyContract>();
        e.MapHub<OtherHub>("/other");
        // The application made another choice: unchanged names, case-sensitive, enums as numbers.
    }, s =>
    {
        s.AddSignalR().AddJsonProtocol(o => o.PayloadSerializerOptions = new JsonSerializerOptions());
        IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint());
    });

    private static async Task<IConnection<TContract>> ConnectLocalAsync<TContract>(TestServer server)
    {
        var connection = server.Services.GetRequiredService<IProximityEndPoint>().Connect<TContract>();
        Assert.True(await connection.StartAsync());
        return connection;
    }

    [Theory]
    [InlineData("server")]
    [InlineData("dotnet")]
    [InlineData("typescript")]
    public async Task Every_sender_produces_the_same_message(string sender)
    {
        await using var server = await StartAsync();
        var raw = await server.ConnectRawAsync<ITestContract>();
        var messages = Listen<ITestContract>(raw, nameof(ITestContract.Move));
        var client = await server.ConnectAsync<ITestContract>();
        var receiver = new TextReceiver();
        client.Client.Attach(receiver);
        await using var node = await NodeClient.StartAsync(server.Url);

        if (sender == "server")
            await (await ConnectLocalAsync<ITestContract>(server)).Notifier.ToAll().NotifyAndWaitAsync(t => t.Move(Step));
        else if (sender == "dotnet")
            await client.Notifier.ToAll().NotifyAndWaitAsync(t => t.Move(Step));
        else
            Assert.False((await node.RunAsync("sendStep")).TryGetProperty("error", out _));

        await Eventually.TrueAsync(() => messages.Count == 1 && receiver.Received.Length == 1 && node.Received.Length == 1);
        AssertSame(Expected, messages[0]);
        AssertSame(Expected, node.Received[0].GetProperty("args")[0].GetRawText());
        Assert.Equal("Move read InProgress null 3 2026-12-29", receiver.Received[0]);
        // Read through the generated type: step.fullName, step.state.
        Assert.Equal("read/InProgress", node.Read[0]);
    }

    [Fact]
    public async Task A_contract_can_choose_another_form()
    {
        await using var server = await StartAsync();
        var raw = await server.ConnectRawAsync<ILegacyContract>();
        var messages = Listen<ILegacyContract>(raw, nameof(ILegacyContract.Move));
        var client = await server.ConnectAsync<ILegacyContract>();
        var receiver = new LegacyReceiver();
        client.Client.Attach(receiver);

        await client.Notifier.ToAll().NotifyAndWaitAsync(t => t.Move(Step));
        await (await ConnectLocalAsync<ILegacyContract>(server)).Notifier.ToAll().NotifyAndWaitAsync(t => t.Move(Step));

        await Eventually.TrueAsync(() => messages.Count == 2 && receiver.Steps.Count == 2);
        Assert.All(messages, m => AssertSame(ExpectedLegacy, m));
        Assert.All(receiver.Steps, s => Assert.Equal(("read", State.InProgress), (s.FullName, s.State)));
    }

    [Fact]
    public async Task Other_hubs_keep_the_json_of_the_application()
    {
        await using var server = await StartAsync();
        await using var other = new HubConnectionBuilder().WithUrl(server.Url + "/other").Build();
        var messages = new List<string>();
        other.On<JsonElement>("step", e => { lock (messages) messages.Add(e.GetRawText()); });
        await other.StartAsync();

        await server.Services.GetRequiredService<IHubContext<OtherHub>>().Clients.All.SendAsync("step", Step);

        await Eventually.TrueAsync(() => messages.Count == 1);
        AssertSame(ExpectedLegacy, messages[0]);
    }

    [Fact]
    public async Task Every_type_survives_the_trip()
    {
        await using var server = await StartAsync();
        var client = await server.ConnectAsync<ITestContract>();
        var receiver = new TextReceiver();
        client.Client.Attach(receiver);
        var value = new Everything
        {
            Id = Guid.NewGuid(), Byte = 1, Short = -2, ULong = ulong.MaxValue, Decimal = 1.10m, Char = 'é', Bytes = [1, 2],
            DateTime = DateTime.UtcNow, DateTimeOffset = DateTimeOffset.Now, Time = new TimeOnly(1, 2), Duration = TimeSpan.FromHours(30),
            Link = new Uri("https://example.org/a"), Raw = JsonSerializer.SerializeToElement(new { a = 1 }), Any = "x", State = State.InProgress,
            Rights = Rights.Read | Rights.Write, Card = new Card("c"), Names = ["n", null], States = [State.Waiting], Scores = new() { ["Key"] = null },
            ByState = new() { [State.InProgress] = [new Card("d")] }, Page = new() { Items = [new Card("e")] }, Numbers = new() { Items = [1, null] },
            Parent = new Everything { Raw = JsonSerializer.SerializeToElement(1) }, URLPath = "/p", Renamed = "r",
        };

        await (await ConnectLocalAsync<ITestContract>(server)).Notifier.ToAll().NotifyAndWaitAsync(t => t.All(value, null));

        await Eventually.TrueAsync(() => receiver.Received.Length == 1);
        Assert.Equal($"All {JsonSerializer.Serialize(value)} ", receiver.Received[0]);
    }

    [Fact]
    public async Task Every_type_has_its_form_on_the_wire()
    {
        await using var server = await StartAsync();
        var raw = await server.ConnectRawAsync<ITestContract>();
        var messages = Listen<ITestContract>(raw, nameof(ITestContract.All));
        var value = new Everything
        {
            Id = Guid.Empty, Byte = 1, Short = -2, ULong = ulong.MaxValue, Decimal = 1.10m, Char = 'é', Bytes = [1, 2],
            DateTime = new DateTime(2026, 12, 29, 1, 2, 3, DateTimeKind.Utc), DateTimeOffset = new DateTimeOffset(2026, 12, 29, 1, 2, 3, TimeSpan.FromHours(2)),
            Time = new TimeOnly(1, 2), Duration = TimeSpan.FromHours(30), Link = new Uri("https://example.org/a"), Raw = JsonSerializer.SerializeToElement(new { A = 1 }), Any = "x",
            State = State.InProgress, Rights = Rights.Read | Rights.Write, Card = new Card("c"), Names = ["n", null], States = [State.Waiting], Scores = new() { ["Key"] = null },
            ByState = new() { [State.InProgress] = [new Card("d")] }, URLPath = "/p", Renamed = "r", Secret = "secret",
        };

        await (await server.ConnectAsync<ITestContract>()).Notifier.ToAll().NotifyAndWaitAsync(t => t.All(value, null));

        await Eventually.TrueAsync(() => messages.Count == 1);
        AssertSame("""
            {"id":"00000000-0000-0000-0000-000000000000","byte":1,"short":-2,"uLong":18446744073709551615,"decimal":1.10,"char":"é","bytes":"AQI=",
             "dateTime":"2026-12-29T01:02:03Z","dateTimeOffset":"2026-12-29T01:02:03+02:00","time":"01:02:00","duration":"1.06:00:00","link":"https://example.org/a",
             "raw":{"A":1},"any":"x","count":null,"state":"InProgress","rights":"Read, Write","card":{"title":"c"},"names":["n",null],"states":["Waiting"],"scores":{"Key":null},
             "byState":{"InProgress":[{"title":"d"}]},"page":{"items":[]},"numbers":{"items":[]},"parent":null,"urlPath":"/p","custom-name":"r"}
            """, messages[0]);
    }

    [Fact]
    public async Task What_a_derived_class_adds_is_not_sent()
    {
        await using var server = await StartAsync();
        var raw = await server.ConnectRawAsync<ITestContract>();
        var messages = Listen<ITestContract>(raw, nameof(ITestContract.Move));

        await (await server.ConnectAsync<ITestContract>()).Notifier.ToAll().NotifyAndWaitAsync(t => t.Move(new SecretStep { FullName = "read", State = State.InProgress, Total = 3, Day = Step.Day }));

        await Eventually.TrueAsync(() => messages.Count == 1);
        AssertSame(Expected, messages[0]);
    }

    private sealed class SecretStep : Step { public string Password { get; set; } = "secret"; }

    [Theory]
    [InlineData("", "{\"FullName\":\"a\"}")]
    [InlineData("[ProximityJson]", "{\"fullName\":\"a\"}")]
    public void The_form_of_an_assembly_applies_to_its_contracts_unless_they_choose(string onContract, string expected)
    {
        var assembly = GeneratorRun.Of($$"""
            [assembly: ProximityJson(Naming = ProximityJsonNaming.Unchanged)]
            public record Dto(string FullName);
            [TypeScript] {{onContract}} public interface IContract { void Call(Dto dto); }
            """).Assembly!;
        var contract = assembly.GetType("IContract")!;
        var write = typeof(ProximityJsonAttribute).Assembly.GetType("SignalR.Proximity.ContractJson`1")!.MakeGenericType(contract).GetMethod("Write")!;

        var written = (object?[])write.Invoke(null, [contract.GetMethod("Call"), new[] { Activator.CreateInstance(assembly.GetType("Dto")!, "a") }])!;

        Assert.Equal(expected, ((JsonElement)written[0]!).GetRawText());
    }

    [Fact]
    public async Task What_cannot_be_written_is_an_error_for_the_sender()
    {
        await using var server = await StartAsync();
        var loop = new Everything { Raw = JsonSerializer.SerializeToElement(1) };
        loop.Parent = loop;

        foreach (var connection in new[] { await ConnectLocalAsync<ITestContract>(server), await server.ConnectAsync<ITestContract>() })
            await Assert.ThrowsAsync<JsonException>(() => connection.Notifier.ToAll().NotifyAndWaitAsync(t => t.All(loop, null)));
    }

    [Fact]
    public async Task A_local_receiver_gets_a_copy_and_not_the_object()
    {
        await using var server = await StartAsync();
        var local = await ConnectLocalAsync<ILegacyContract>(server);
        var receiver = new LegacyReceiver();
        local.Client.Attach(receiver);

        await local.Notifier.ToAll().NotifyAndWaitAsync(t => t.Move(Step));

        await Eventually.TrueAsync(() => receiver.Steps.Count == 1);
        Assert.NotSame(Step, receiver.Steps[0]);
        Assert.Equal(Step.FullName, receiver.Steps[0].FullName);
    }

    public interface IOwnForm { void Send(Own value); }

    [System.Text.Json.Serialization.JsonConverter(typeof(OwnConverter))]
    public enum Own { InProgress }

    private sealed class OwnConverter : System.Text.Json.Serialization.JsonConverter<Own>
    {
        public override Own Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.GetString() == "in-progress" ? Own.InProgress : throw new JsonException();
        public override void Write(Utf8JsonWriter writer, Own value, JsonSerializerOptions options) => writer.WriteStringValue("in-progress");
    }

    [Fact]
    public async Task An_enum_keeps_its_own_converter()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<IOwnForm>());
        var raw = await server.ConnectRawAsync<IOwnForm>();
        var messages = Listen<IOwnForm>(raw, nameof(IOwnForm.Send));
        var client = await server.ConnectAsync<IOwnForm>();

        await client.Notifier.ToAll().NotifyAndWaitAsync(t => t.Send(Own.InProgress));

        await Eventually.TrueAsync(() => messages.Count == 1);
        Assert.Equal("\"in-progress\"", messages[0]);
    }

    [Fact]
    public async Task An_end_point_with_another_json_library_sends_the_same_message()
    {
        await using var server = await StartAsync();
        var raw = await server.ConnectRawAsync<ITestContract>();
        var messages = Listen<ITestContract>(raw, nameof(ITestContract.Move));
        var client = await server.ConnectAsync<ITestContract>(configure: b => b.ConfigureHubConnectionBuilder(h => h.AddNewtonsoftJsonProtocol()));

        await client.Notifier.ToAll().NotifyAndWaitAsync(t => t.Move(Step));

        await Eventually.TrueAsync(() => messages.Count == 1);
        AssertSame(Expected, messages[0]);
    }

    private static List<string> Listen<TContract>(HubConnection raw, string method)
    {
        var messages = new List<string>();
        var key = typeof(TContract).GetMethod(method)!;
        raw.On(MethodDescriptor.GetMethodKey(key), [.. key.GetParameters().Select(_ => typeof(JsonElement))], arguments =>
        {
            lock (messages) messages.Add(((JsonElement)arguments[0]!).GetRawText());
            return Task.CompletedTask;
        });
        return messages;
    }

    private static void AssertSame(string expected, string actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)), $"Expected {expected}, got {actual}");

    public class OtherHub : Hub;

    private sealed class LegacyReceiver : ILegacyContract
    {
        public List<Step> Steps { get; } = [];
        public void Move(Step step) { lock (Steps) Steps.Add(step); }
    }
}
