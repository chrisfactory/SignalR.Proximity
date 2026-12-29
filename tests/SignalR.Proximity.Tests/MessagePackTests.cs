using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>Contracts also work with the MessagePack protocol, which has its own form.</summary>
public class MessagePackTests
{
    private static Task<TestServer> StartAsync() => TestServer.StartAsync(e => e.MapProximity<IContract>(), s =>
    {
        s.AddSignalR().AddMessagePackProtocol();
        IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint(UseMessagePack));
    });

    private static void UseMessagePack(IProximityEndPointBuilder endPoint) => endPoint.ConfigureHubConnectionBuilder(h => h.AddMessagePackProtocol());

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Every_argument_arrives_remote_or_local(bool fromLocal)
    {
        await using var server = await StartAsync();
        var remote = await server.ConnectAsync<IContract>("alice", UseMessagePack);
        var local = server.Services.GetRequiredService<IProximityEndPoint>().Connect<IContract>();
        Assert.True(await local.StartAsync());
        var (atRemote, atLocal) = (new Receiver(), new Receiver());
        remote.Client.Attach(atRemote);
        local.Client.Attach(atLocal);
        var order = new Order
        {
            FullName = "é", State = State.Done, Id = Guid.NewGuid(), At = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), Price = 1.10m,
            Total = 9007199254740993, Bytes = [1, 2], Lines = [new Line { Label = "l", State = State.Done }], Scores = new() { ["k"] = 1 },
        };
        var notifier = (fromLocal ? local : remote).Notifier.ToAll();

        await notifier.NotifyAsync(t => t.Text("x"));
        await notifier.NotifyAsync(t => t.Numbers(1, true, 1.5, null, [2, 3]));
        await notifier.NotifyAsync(t => t.Send(order));
        await notifier.NotifyAsync(t => t.SendMany([order], State.Done, [State.Waiting, State.Done]));

        string[] expected = [
            """Text ["x"]""",
            "Numbers [1,true,1.5,null,[2,3]]",
            $"Send [{JsonSerializer.Serialize(order)}]",
            $"SendMany [[{JsonSerializer.Serialize(order)}],1,[0,1]]"];
        await Eventually.TrueAsync(() => atRemote.Received.Length == 4 && atLocal.Received.Length == 4);
        Assert.Equal(expected.Order(), atRemote.Received.Order());
        Assert.Equal(expected.Order(), atLocal.Received.Order());
        // The program still knows who sent what it receives.
        Assert.All(atLocal.Senders, s => Assert.Equal(fromLocal ? local.ConnectionId : remote.ConnectionId, s));
        await local.StopAsync();
    }

    [Fact]
    public async Task Another_resolver_that_reads_enums_as_numbers_works_too()
    {
        static void Configure(MessagePackHubProtocolOptions o) => o.SerializerOptions = MessagePack.Resolvers.ContractlessStandardResolver.Options;
        await using var server = await TestServer.StartAsync(e => e.MapProximity<IContract>(), s => s.AddSignalR().AddMessagePackProtocol(Configure));
        var client = await server.ConnectAsync<IContract>(configure: b => b.ConfigureHubConnectionBuilder(h => h.AddMessagePackProtocol(Configure)));
        var receiver = new Receiver();
        client.Client.Attach(receiver);

        await client.Notifier.ToAll().NotifyAsync(t => t.SendMany([], State.Done, [State.Waiting, State.Done]));

        await Eventually.TrueAsync(() => receiver.Received.Length == 1);
        Assert.Equal("SendMany [[],1,[0,1]]", receiver.Received[0]);
    }

    [Fact]
    public async Task An_array_of_enums_keeps_its_dimensions()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<IBoard>(), s => s.AddSignalR().AddMessagePackProtocol());
        var client = await server.ConnectAsync<IBoard>(configure: UseMessagePack);
        var received = new TaskCompletionSource<State[,]>();
        client.Client.Attach(new Board(received));
        State[,] cells = { { State.Done, State.Waiting }, { State.Waiting, State.Done } };

        await client.Notifier.ToAll().NotifyAsync(t => t.Show(cells));

        Assert.Equal(cells, await received.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    public interface IBoard
    {
        void Show(State[,] cells);
    }

    private sealed class Board(TaskCompletionSource<State[,]> received) : IBoard
    {
        public void Show(State[,] cells) => received.TrySetResult(cells);
    }

    public enum State { Waiting, Done }

    public class Line
    {
        public string Label { get; set; } = "";
        public State? State { get; set; }
    }

    public class Order
    {
        public string FullName { get; set; } = "";
        public State State { get; set; }
        public Guid Id { get; set; }
        public DateTime At { get; set; }
        public decimal Price { get; set; }
        public long Total { get; set; }
        public byte[] Bytes { get; set; } = [];
        public List<Line> Lines { get; set; } = [];
        public Dictionary<string, int> Scores { get; set; } = [];
        public string? Nothing { get; set; }
    }

    public interface IContract
    {
        void Text(string value);
        void Numbers(int count, bool done, double ratio, int? optional, List<int> values);
        void Send(Order order);
        void SendMany(Order[] orders, State state, List<State> states);
    }

    private sealed class Receiver : IContract
    {
        private readonly List<string> _received = [];
        private readonly List<string?> _senders = [];

        public string[] Received { get { lock (_received) return [.. _received]; } }
        public string?[] Senders { get { lock (_received) return [.. _senders]; } }

        public void Text(string value) => Add(nameof(Text), value);
        public void Numbers(int count, bool done, double ratio, int? optional, List<int> values) => Add(nameof(Numbers), count, done, ratio, optional, values);
        public void Send(Order order) => Add(nameof(Send), order);
        public void SendMany(Order[] orders, State state, List<State> states) => Add(nameof(SendMany), orders, state, states);

        private void Add(string method, params object?[] arguments)
        {
            lock (_received)
            {
                _received.Add($"{method} {JsonSerializer.Serialize(arguments)}");
                _senders.Add(ProximitySender.Current?.ConnectionId);
            }
        }
    }
}
