using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// Sends to those who monitor, one message after the other: a list and the changes around it arrive in the order in which they happened.
    /// </summary>
    internal sealed class MonitoringFeed
    {
        private static readonly string ListedKey = KeyOf(nameof(IProximityMonitoring.Listed));
        private static readonly string ConnectedKey = KeyOf(nameof(IProximityMonitoring.Connected));
        private static readonly string DisconnectedKey = KeyOf(nameof(IProximityMonitoring.Disconnected));

        private readonly IServiceProvider _services;
        private readonly ProximityHubRegistry _hubs;
        private readonly ILogger _logger;
        private readonly Channel<Message> _messages = Channel.CreateUnbounded<Message>(new UnboundedChannelOptions { SingleReader = true });
        private int _started;

        public MonitoringFeed(IServiceProvider services, ProximityHubRegistry hubs, ILogger<MonitoringFeed> logger)
        {
            _services = services;
            _hubs = hubs;
            _logger = logger;
        }

        public void Connected(Func<ProximityConnectionInfo> connection)
        {
            if (_hubs.IsMapped(typeof(MonitoringHub)))
                _ = Send(null, ConnectedKey, connection());
        }

        public void Disconnected(Func<ProximityConnectionInfo> connection, bool requested)
        {
            if (_hubs.IsMapped(typeof(MonitoringHub)))
                _ = Send(null, DisconnectedKey, connection(), requested);
        }

        public Task Listed(string asker, ProximityConnectionInfo[] connections) => Send(asker, ListedKey, new object[] { connections });

        private Task Send(string? connectionId, string method, params object[] arguments)
        {
            var message = new Message(connectionId, method, arguments);
            _messages.Writer.TryWrite(message);
            if (Interlocked.Exchange(ref _started, 1) == 0)
                using (ExecutionContext.SuppressFlow()) // it does not belong to whoever comes first
                    _ = Task.Run(SendAllAsync);
            return message.Sent.Task;
        }

        private async Task SendAllAsync()
        {
            var clients = _services.GetRequiredService<IHubContext<MonitoringHub>>().Clients;
            await foreach (var message in _messages.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    var target = message.ConnectionId == null ? clients.All : clients.Client(message.ConnectionId);
                    await target.SendCoreAsync(message.Method, message.Arguments).ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    _logger.LogError(error, "The message {Method} could not be sent to those who monitor.", message.Method);
                }
                message.Sent.TrySetResult();
            }
        }

        private static string KeyOf(string method) => MethodDescriptor.GetMethodKey(typeof(IProximityMonitoring).GetMethod(method)!);

        private sealed record Message(string? ConnectionId, string Method, object[] Arguments)
        {
            public TaskCompletionSource Sent { get; } = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
