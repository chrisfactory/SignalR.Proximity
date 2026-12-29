using Microsoft.Extensions.Hosting;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// Makes the program wait, when it stops, for its hubs to be done with local connections, as the web server does for remote ones.
    /// Without it OnDisconnectedAsync could run after the services are disposed.
    /// </summary>
    internal sealed class LocalConnections : IHostedService
    {
        private readonly ConcurrentDictionary<Task, bool> _open = new ConcurrentDictionary<Task, bool>();

        public void Add(Task connection)
        {
            _open.TryAdd(connection, true);
            connection.ContinueWith(c => _open.TryRemove(c, out _), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        // The connections are already closing: ApplicationStopping comes first.
        public Task StopAsync(CancellationToken cancellationToken) => Task.WhenAny(Task.WhenAll(_open.Keys), Task.Delay(Timeout.Infinite, cancellationToken));
    }
}
