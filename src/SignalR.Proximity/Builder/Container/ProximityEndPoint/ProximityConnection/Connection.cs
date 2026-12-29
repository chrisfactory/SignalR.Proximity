using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    internal class Connection<TContract> : IConnection<TContract>
    {
        /// <summary>How long a stop without cancellation token waits when nothing leaves any more.</summary>
        private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(5);

        private readonly HubConnection _connection;
        private readonly IRetryPolicy _policy;
        private readonly Lazy<INotifier<TContract>> _notifier;
        private readonly Lazy<IClient<TContract>> _client;
        private readonly JoinedGroups _groups;

        public Connection(
            HubConnection connection,
            IRetryPolicy policy,
            Lazy<INotifier<TContract>> notifier,
            Lazy<IClient<TContract>> client,
            SendQueue queue,
            JoinedGroups groups)
        {
            Queue = queue;
            _connection = connection;
            _policy = policy;
            _notifier = notifier;
            _client = client;
            _groups = groups;
        }


        internal SendQueue Queue { get; }

        public INotifier<TContract> Notifier { get { return _notifier.Value; } }
        public IClient<TContract> Client { get { return _client.Value; } }

        public string? ConnectionId { get { return _connection.ConnectionId; } }

        public Task<bool> StartAsync(CancellationToken cancellationToken = default)
        {
            if (_connection.State == HubConnectionState.Disconnected)
                _groups.Forget();
            return _connection.StartWithRetryAsync(_policy, cancellationToken);
        }

        public async Task StopAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                await (cancellationToken.CanBeCanceled ? Queue.FlushAsync(cancellationToken) : Queue.FlushAsync(FlushTimeout)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Close all the same: what is left ends in the logger.
                cancellationToken = default;
            }
            await _connection.StopAsync(cancellationToken).ConfigureAwait(false);
            // The program may end right after: let the logger receive the errors first.
            using var errors = new CancellationTokenSource(FlushTimeout);
            try
            {
                await Queue.FlushAsync(errors.Token).ConfigureAwait(false);
                await Queue.FlushErrorsAsync(errors.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

    }
}
