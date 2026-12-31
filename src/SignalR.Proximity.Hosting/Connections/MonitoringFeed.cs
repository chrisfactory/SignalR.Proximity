using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// Sends to those who monitor, once they are accepted. Each has its own queue: a list and the changes around it arrive in the order in which they happened,
    /// and a slow one delays nobody.
    /// </summary>
    internal sealed class MonitoringFeed
    {
        // As many as the notifications that a client keeps.
        private readonly int _limit = 10_000;

        private static readonly string ListedKey = KeyOf(nameof(IProximityMonitoring.Listed));
        private static readonly string ConnectedKey = KeyOf(nameof(IProximityMonitoring.Connected));
        private static readonly string DisconnectedKey = KeyOf(nameof(IProximityMonitoring.Disconnected));

        private readonly IServiceProvider _services;
        private readonly ILogger _logger;
        private readonly ConcurrentDictionary<string, Screen> _screens = new ConcurrentDictionary<string, Screen>();

        public MonitoringFeed(IServiceProvider services, ILogger<MonitoringFeed> logger)
        {
            _services = services;
            _logger = logger;
        }

        /// <summary>From now on, a connection receives the changes.</summary>
        public void Open(HubCallerContext monitor)
        {
            var screen = new Screen(monitor, Channel.CreateBounded<Message>(new BoundedChannelOptions(_limit) { SingleReader = true }));
            _screens[monitor.ConnectionId] = screen;
            monitor.OnEnded(() =>
            {
                _screens.TryRemove(monitor.ConnectionId, out _);
                screen.Queue.Writer.TryComplete();
            });
            using (ExecutionContext.SuppressFlow()) // it lasts longer than the request
                _ = Task.Run(() => SendAllAsync(screen));
        }

        public void Connected(ClientConnection connection) => SendToAll(connection, c => new Message(ConnectedKey, () => new object[] { c.Value }));

        public void Disconnected(ClientConnection connection) => SendToAll(connection, c => new Message(DisconnectedKey, () => new object[] { c.Value, connection.IsCut }));

        /// <summary>Ends once the list is sent.</summary>
        public Task Listed(string asker, Lazy<ProximityConnectionInfo>[] connections)
        {
            var message = new Message(ListedKey, () => new object[] { connections.Select(c => c.Value).ToArray() });
            return _screens.TryGetValue(asker, out var screen) && screen.Queue.Writer.TryWrite(message) ? message.Sent.Task : Task.CompletedTask;
        }

        private void SendToAll(ClientConnection connection, Func<Lazy<ProximityConnectionInfo>, Message> write)
        {
            if (_screens.IsEmpty)
                return;
            var description = connection.Describe();
            foreach (var screen in _screens.Values)
                // A change that is lost would make the screen wrong for good: it comes back and asks the list again.
                if (!screen.Queue.Writer.TryWrite(write(description)) && screen.Queue.Writer.TryComplete())
                {
                    _logger.LogWarning("A connection that monitors is too slow: {Limit} messages are waiting. It is closed, to start anew.", _limit);
                    screen.Monitor.Close();
                }
        }

        private async Task SendAllAsync(Screen screen)
        {
            var client = _services.GetRequiredService<IHubContext<MonitoringHub>>().Clients.Client(screen.Monitor.ConnectionId);
            await foreach (var message in screen.Queue.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    await client.SendCoreAsync(message.Method, message.Write()).ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    _logger.LogError(error, "The message {Method} could not be sent to a connection that monitors.", message.Method);
                }
                message.Sent.TrySetResult();
            }
        }

        private static string KeyOf(string method) => MethodDescriptor.GetMethodKey(typeof(IProximityMonitoring).GetMethod(method)!);

        private sealed record Screen(HubCallerContext Monitor, Channel<Message> Queue);

        private sealed record Message(string Method, Func<object[]> Write)
        {
            public TaskCompletionSource Sent { get; } = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
