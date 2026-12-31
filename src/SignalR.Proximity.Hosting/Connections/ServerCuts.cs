using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>Shares the cuts between the servers that share their messages: each one listens to the others, and cuts its own clients.</summary>
    internal sealed class ServerCuts : IHostedService
    {
        // A group rather than everyone: SignalR may believe that it listens to everyone when Redis was down at the start.
        private const string Servers = "servers";
        private const string Cut = "Cut";
        private static readonly Type[] CutParameters = { typeof(string), typeof(string[]), typeof(string[]), typeof(string[]), typeof(string[]) };
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan Pause = TimeSpan.FromSeconds(5);

        private readonly string _name = Guid.NewGuid().ToString("N");
        private readonly CancellationTokenSource _stopping = new CancellationTokenSource();
        private readonly IServiceProvider _application;
        private readonly ConnectionRegistry _connections;
        private readonly ILogger _logger;
        private readonly Lazy<HubLifetimeManager<ServerCutsHub>?> _others;
        private Task _listening = Task.CompletedTask;

        public ServerCuts(IServiceProvider application, ConnectionRegistry connections, ILogger<ServerCuts> logger)
        {
            _application = application;
            _connections = connections;
            _logger = logger;
            _others = new Lazy<HubLifetimeManager<ServerCutsHub>?>(FindOthers);
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            if (_others.Value is not { } others)
                return;
            _listening = ListenAsync(others, _stopping.Token);
            // Before the first client, so that no cut is missed. An application whose backplane is down starts all the same.
            await Task.WhenAny(_listening, Task.Delay(Pause, cancellationToken)).ConfigureAwait(false);
            if (!_listening.IsCompleted)
                _logger.LogWarning("This server does not hear the others yet: until then, a disconnection asked on another server does not reach its clients.");
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            _stopping.Cancel();
            return Task.CompletedTask;
        }

        /// <summary>Ends once the others are told, not once they are done.</summary>
        public async Task TellAsync(ConnectionTarget target, string[]? contracts)
        {
            if (_others.Value is not { } others)
                return;
            var arguments = new object?[] { _name, target.UserNames?.ToArray(), target.GroupNames?.ToArray(), target.ConnectionIds?.ToArray(), contracts };
            try
            {
                await others.SendGroupAsync(Servers, Cut, arguments).WaitAsync(Limit).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                _logger.LogError(error, "The other servers could not be told to disconnect clients.");
                throw new HubException("The clients of this server are disconnected, but the other servers could not be told.");
            }
        }

        /// <summary>Ends once this server hears the others. The backplane then subscribes again by itself.</summary>
        private async Task ListenAsync(HubLifetimeManager<ServerCutsHub> others, CancellationToken stopping)
        {
            var protocols = _application.GetRequiredService<IHubProtocolResolver>().AllProtocols;
            while (!stopping.IsCancellationRequested)
            {
                // A new one each time: the backplane would believe that the previous one is already subscribed.
                var listener = new ServerListener(protocols, CutParameters, Receive, _application.GetRequiredService<ILoggerFactory>());
                try
                {
                    await others.OnConnectedAsync(listener).ConfigureAwait(false);
                    await others.AddToGroupAsync(listener.ConnectionId, Servers, stopping).ConfigureAwait(false);
                    return;
                }
                catch (Exception error)
                {
                    _logger.LogDebug(error, "This server does not hear the others.");
                }
                await Quietly(() => others.OnDisconnectedAsync(listener)).ConfigureAwait(false);
                await Quietly(() => Task.Delay(Pause, stopping)).ConfigureAwait(false);
            }
        }

        private static async Task Quietly(Func<Task> action)
        {
            try
            {
                await action().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The next attempt says whether it matters.
            }
        }

        private void Receive(object?[] arguments)
        {
            // The one that tells has already cut its own clients.
            if (arguments[0] as string == _name)
                return;
            _ = _connections.CutAsync(ConnectionTarget.Of(arguments[1] as string[], arguments[2] as string[], arguments[3] as string[]), arguments[4] as string[]);
        }

        private HubLifetimeManager<ServerCutsHub>? FindOthers()
        {
            var manager = _application.GetService<HubLifetimeManager<ServerCutsHub>>();
            // Azure SignalR Service only knows the hubs that are mapped, and this one must not be.
            return manager is null or DefaultHubLifetimeManager<ServerCutsHub>
                || manager.GetType().Namespace?.StartsWith("Microsoft.Azure.SignalR", StringComparison.Ordinal) == true ? null : manager;
        }
    }
}
