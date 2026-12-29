using Microsoft.Extensions.Hosting;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// Closes the local connections when the program stops, once its services are stopped: they may still send until then.
    /// Then waits for the hubs to be done with them. Without it OnDisconnectedAsync could run after the services are disposed.
    /// </summary>
    internal sealed class LocalConnections : IHostedLifecycleService
    {
        private readonly ConcurrentDictionary<Task, bool> _open = new ConcurrentDictionary<Task, bool>();
        private readonly CancellationTokenSource _closing = new CancellationTokenSource();

        /// <summary>Gets the token that closes the connections.</summary>
        public CancellationToken Closing => _closing.Token;

        public void Add(Task connection)
        {
            _open.TryAdd(connection, true);
            connection.ContinueWith(c => _open.TryRemove(c, out _), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        public Task StoppedAsync(CancellationToken cancellationToken)
        {
            _closing.Cancel();
            return Task.WhenAny(Task.WhenAll(_open.Keys), Task.Delay(Timeout.Infinite, cancellationToken));
        }

        public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
