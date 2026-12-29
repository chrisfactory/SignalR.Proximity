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
        private readonly ConnectionStatus _status;
        private CancellationTokenSource _stopped = new CancellationTokenSource();

        public Connection(
            HubConnection connection,
            IRetryPolicy policy,
            Lazy<INotifier<TContract>> notifier,
            Lazy<IClient<TContract>> client,
            SendQueue queue,
            JoinedGroups groups,
            ConnectionStatus status)
        {
            Queue = queue;
            _connection = connection;
            _policy = policy;
            _notifier = notifier;
            _client = client;
            _groups = groups;
            _status = status;
        }


        internal SendQueue Queue { get; }

        public INotifier<TContract> Notifier { get { return _notifier.Value; } }
        public IClient<TContract> Client { get { return _client.Value; } }

        public string? ConnectionId { get { return _connection.ConnectionId; } }

        public HubConnectionState State => _status.State;

        public IDisposable OnConnected(Action callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            return _status.OnConnected(() => { callback(); return Task.CompletedTask; });
        }

        public IDisposable OnConnected(Func<Task> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            return _status.OnConnected(callback);
        }

        public IDisposable OnStateChanged(Action<HubConnectionState> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            return _status.OnStateChanged(state => { callback(state); return Task.CompletedTask; });
        }

        public IDisposable OnStateChanged(Func<HubConnectionState, Task> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            return _status.OnStateChanged(callback);
        }

        public async Task<bool> StartAsync(CancellationToken cancellationToken = default)
        {
            var stopped = Volatile.Read(ref _stopped).Token;
            if (_connection.State == HubConnectionState.Disconnected)
            {
                _groups.Forget();
                _status.Starting();
            }
            var started = false;
            try
            {
                using var ends = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stopped);
                started = await _connection.StartWithRetryAsync(_policy, ends.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stopped.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                // StopAsync ends the attempts.
            }
            finally
            {
                if (started)
                    _status.Started();
                else
                    _status.NotStarted();
            }
            return started;
        }

        public async Task StopAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Exchange(ref _stopped, new CancellationTokenSource()).Cancel();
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
            _status.Stopped();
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
