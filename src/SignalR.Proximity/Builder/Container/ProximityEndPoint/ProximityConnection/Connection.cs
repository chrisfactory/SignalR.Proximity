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
        private readonly Lazy<INotifier<TContract>> _notifier;
        private readonly Lazy<IClient<TContract>> _client;
        private readonly Connector _connector;
        private readonly ConnectionStatus _status;
        private readonly LatestCalls _latest;
        private volatile Task _stopping = Task.CompletedTask;

        public Connection(
            HubConnection connection,
            Lazy<INotifier<TContract>> notifier,
            Lazy<IClient<TContract>> client,
            SendQueue queue,
            LatestCalls latest,
            Connector connector,
            ConnectionStatus status)
        {
            Queue = queue;
            _latest = latest;
            _connection = connection;
            _notifier = notifier;
            _client = client;
            _connector = connector;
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

        public IDisposable OnRefused(Action<ConnectionRefusal> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            return _status.OnRefused(refusal => { callback(refusal); return Task.CompletedTask; });
        }

        public IDisposable OnRefused(Func<ConnectionRefusal, Task> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            return _status.OnRefused(callback);
        }

        public async Task<bool> StartAsync(CancellationToken cancellationToken = default)
        {
            var lastStop = _connector.LastStop;
            // Otherwise this start would find the connection still open, then lose it. Whoever stops it has the error of the stop.
            await _stopping.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                return await _connector.StartAsync(lastStop, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }

        public Task StopAsync(CancellationToken cancellationToken = default) => _stopping = SendThenStopAsync(_connector.Stopping(), cancellationToken);

        private async Task SendThenStopAsync(Task attempts, CancellationToken cancellationToken)
        {
            try
            {
                _latest.SendAll();
                await (cancellationToken.CanBeCanceled ? Queue.FlushAsync(cancellationToken) : Queue.FlushAsync(FlushTimeout)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Close all the same: what is left ends in the logger.
                cancellationToken = default;
            }
            try
            {
                await attempts.ConfigureAwait(false);
                await _connection.StopAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _connector.Stopped();
            }
            // The program may end right after: let the logger receive the errors first.
            using var errors = new CancellationTokenSource(FlushTimeout);
            try
            {
                await Queue.FlushAsync(errors.Token).ConfigureAwait(false);
                // Those that the end of the connection interrupted.
                _latest.SendAll();
                await Queue.FlushAsync(errors.Token).ConfigureAwait(false);
                await Queue.FlushErrorsAsync(errors.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

    }
}
