using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    /// <summary>
    /// Brings a connection to the point where the server can reach it, at the first start and after each cut.
    /// </summary>
    /// <remarks>
    /// SignalR says "connected" as soon as the server accepts the connection, a little before the server can send to it: a message sent
    /// meanwhile is lost without any error. An attempt therefore ends with the answer to a call, which the server only gives afterwards.
    /// Without this answer it is a failed attempt like any other: the retry policy chooses the next one.
    /// After a cut, SignalR makes the attempts itself, until one is accepted.
    /// </remarks>
    internal sealed class Connector
    {
        /// <summary>More, a timer refuses.</summary>
        private static readonly TimeSpan LongestWait = TimeSpan.FromDays(24);

        private readonly HubConnection _connection;
        private readonly Retries _retries;
        private readonly JoinedGroups _groups;
        private readonly ConnectionStatus _status;
        private readonly bool _isLocal;
        private readonly object _lock = new object();
        private Attempts? _current;
        private int _stops;
        private int _lastStop;

        public Connector(HubConnection connection, Retries retries, JoinedGroups groups, ConnectionStatus status, IConnectionTransport? transport = null)
        {
            _connection = connection;
            _retries = retries;
            _groups = groups;
            _status = status;
            _isLocal = transport != null;
            // These events may come late: what counts is the connection as it is now.
            connection.Reconnecting += _ => { Observe(); return Task.CompletedTask; };
            connection.Closed += _ => { Observe(); return Task.CompletedTask; };
            connection.Reconnected += id => { Accepted(id); return Task.CompletedTask; };
        }

        /// <summary>The number of the last stop. A start gives the one it knows: a later stop ends it.</summary>
        public int LastStop { get { lock (_lock) return _lastStop; } }

        /// <summary>Waits until the connection is ready. False once the retry policy has given up, or when the connection is stopped.</summary>
        public async Task<bool> StartAsync(int lastStop, CancellationToken cancellationToken)
        {
            var attempts = await JoinAsync(lastStop, cancellationToken).ConfigureAwait(false);
            if (attempts == null)
                return true;
            try
            {
                return await attempts.Result.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (Leave(attempts))
                    await attempts.Run.ConfigureAwait(false);
                throw;
            }
        }

        /// <summary>Ends the attempts, and those who wait for them. The caller then closes the connection.</summary>
        /// <returns>The end of the attempts.</returns>
        public Task Stopping()
        {
            Attempts? attempts;
            lock (_lock)
            {
                _stops++;
                _lastStop++;
                attempts = _current;
                if (attempts != null)
                    attempts.Ended = true;
                _current = null;
            }
            attempts?.Result.TrySetResult(false);
            attempts?.Cancellation.Cancel();
            return attempts?.Run ?? Task.CompletedTask;
        }

        public void Stopped()
        {
            lock (_lock)
            {
                _stops--;
                _retries.IsReturning = false;
            }
            Observe();
        }

        /// <summary>The attempts under way, or new ones. Null when the connection is ready.</summary>
        private async Task<Attempts?> JoinAsync(int lastStop, CancellationToken cancellationToken)
        {
            while (true)
            {
                Attempts ending;
                lock (_lock)
                {
                    if (_lastStop != lastStop)
                        return Attempts.Stopped();
                    Observe();
                    if (_current == null)
                    {
                        if (_status.State == HubConnectionState.Connected)
                            return null;
                        _groups.Forget();
                        _status.Change(HubConnectionState.Connecting);
                        _current = new Attempts(isStart: true);
                        Begin(_current, accepted: false);
                    }
                    if (!_current.Ended)
                    {
                        _current.Waiting++;
                        return _current;
                    }
                    ending = _current;
                }
                await ending.Run.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>One caller gives up. True when nobody else wants this start, which then ends.</summary>
        private bool Leave(Attempts attempts)
        {
            lock (_lock)
            {
                // The application already had a connection that comes back: it only gives up waiting for it.
                if (--attempts.Waiting > 0 || !attempts.IsStart || _current != attempts)
                    return false;
                attempts.Ended = true;
            }
            attempts.Cancellation.Cancel();
            return true;
        }

        /// <summary>Follows what happens to the connection by itself. During the attempts made here, their result tells it.</summary>
        private void Observe()
        {
            lock (_lock)
            {
                if (_current?.Running == true)
                    return;
                if (_connection.State == HubConnectionState.Reconnecting)
                {
                    if (_stops == 0)
                        _current ??= new Attempts(isStart: false);
                    _status.Change(HubConnectionState.Reconnecting);
                }
                else if (_connection.State == HubConnectionState.Disconnected && _stops == 0 && _retries.IsReturning)
                {
                    // The hub failed just after it accepted the connection: SignalR gives up, although nobody asked for it.
                    _current ??= new Attempts(isStart: false);
                    Begin(_current, accepted: false);
                }
                else if (_connection.State == HubConnectionState.Disconnected)
                {
                    _status.Change(HubConnectionState.Disconnected);
                    _current?.Result.TrySetResult(false);
                    _current = null;
                }
            }
        }

        /// <summary>SignalR has brought the connection back: this attempt is not over yet.</summary>
        private void Accepted(string? id)
        {
            lock (_lock)
            {
                // Cut again meanwhile: SignalR goes on. Otherwise a start or a stop deals with the connection.
                if (_stops > 0 || _current?.Running == true || !IsOpen(id))
                    return;
                _current ??= new Attempts(isStart: false);
                Begin(_current, accepted: true);
            }
        }

        private void Begin(Attempts attempts, bool accepted)
        {
            attempts.Running = true;
            _retries.Paused = true;
            _retries.IsReturning = false;
            if (attempts.IsStart)
                _retries.Begin();
            else
                _status.Change(HubConnectionState.Reconnecting); // SignalR may tell the cut after the connection is back
            attempts.Run = Task.Run(() => RunAsync(attempts, accepted));
        }

        private async Task RunAsync(Attempts attempts, bool accepted)
        {
            var token = attempts.Cancellation.Token;
            var context = new RetryContext();
            var start = Stopwatch.GetTimestamp();
            try
            {
                while (true)
                {
                    var isOpen = false;
                    try
                    {
                        if (!accepted)
                            await _connection.StartAsync(token).ConfigureAwait(false);
                        accepted = false;
                        isOpen = true;
                        var id = _connection.ConnectionId;
                        await ReachAsync(id, joinAgain: !attempts.IsStart || context.PreviousRetryCount > 0, token).ConfigureAwait(false);
                        if (Ready(attempts, id))
                            return;
                        context.RetryReason = new InvalidOperationException("The connection was lost before the server could reach it.");
                    }
                    catch (Exception ex) when (ex is not HubNotMappedException && !attempts.Ended)
                    {
                        context.RetryReason = ex;
                    }
                    if (isOpen)
                        _retries.NotOpened(context.RetryReason!);
                    await CloseAsync().ConfigureAwait(false);
                    context.ElapsedTime = Stopwatch.GetElapsedTime(start);
                    var delay = _retries.Next(context, attempts.IsStart);
                    context.PreviousRetryCount++;
                    if (delay == null)
                    {
                        if (attempts.IsStart && !_retries.Told(context.RetryReason))
                            _status.Report("The connection of {0} could not start.", context.RetryReason!);
                        break;
                    }
                    await Task.Delay(delay.Value, token).ConfigureAwait(false);
                }
                GiveUp(attempts, null);
            }
            catch (Exception ex)
            {
                // When the connection is stopped, what is left still has to be sent: whoever stops it closes it.
                bool isCurrent;
                lock (_lock)
                    isCurrent = _current == attempts;
                if (isCurrent)
                    await CloseAsync().ConfigureAwait(false);
                GiveUp(attempts, attempts.Ended ? null : ex);
            }
        }

        /// <summary>Waits until the server can reach the connection, then joins its groups again.</summary>
        private async Task ReachAsync(string? id, bool joinAgain, CancellationToken cancellationToken)
        {
            // The time SignalR leaves to a server that says nothing: this one may say that it is alive, and never answer.
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            // None for a local connection, since a debugger may hold the program.
            if (!_isLocal)
                limit.CancelAfter(_connection.ServerTimeout < LongestWait ? _connection.ServerTimeout : LongestWait);
            try
            {
                await _groups.AskNothingAsync(limit.Token).ConfigureAwait(false);
            }
            catch (HubException) when (IsOpen(id))
            {
                // A hub that refuses the call has answered too.
            }
            catch (OperationCanceledException ex) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"The server accepted the connection, but did not answer within {_connection.ServerTimeout}.", ex);
            }
            if (joinAgain)
                await _groups.JoinAgainAsync(cancellationToken).ConfigureAwait(false);
        }

        private bool IsOpen(string? id) => _connection.State == HubConnectionState.Connected && _connection.ConnectionId == id;

        /// <summary>Tells that the connection is ready, unless it has been lost or stopped meanwhile.</summary>
        private bool Ready(Attempts attempts, string? id)
        {
            lock (_lock)
            {
                if (attempts.Ended)
                    throw new OperationCanceledException();
                if (!IsOpen(id))
                    return false;
                _current = null;
                _retries.Paused = false;
                _retries.Connected();
                _status.Connected();
                attempts.Result.TrySetResult(true);
                // Cut just now: the event was not for us.
                Observe();
                return true;
            }
        }

        private void GiveUp(Attempts attempts, Exception? error)
        {
            lock (_lock)
                if (_current == attempts)
                {
                    _current = null;
                    _status.Change(HubConnectionState.Disconnected);
                }
            if (error != null)
                attempts.Result.TrySetException(error);
            else
                attempts.Result.TrySetResult(false);
        }

        private async Task CloseAsync()
        {
            try
            {
                await _connection.StopAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // It was already lost: the reason is known.
            }
        }

        /// <summary>What brings the connection to be ready, or gives up.</summary>
        private sealed class Attempts
        {
            public Attempts(bool isStart) => IsStart = isStart;

            /// <summary>None: the connection was stopped after the call to start it.</summary>
            public static Attempts Stopped()
            {
                var none = new Attempts(isStart: true) { Ended = true };
                none.Result.SetResult(false);
                return none;
            }

            /// <summary>Asked by the application, otherwise the return after a cut.</summary>
            public bool IsStart { get; }

            /// <summary>The attempts are made here, otherwise by SignalR.</summary>
            public bool Running { get; set; }

            public Task Run { get; set; } = Task.CompletedTask;

            /// <summary>Nobody wants them any more. Set just before the cancellation, which must not run in the lock.</summary>
            public volatile bool Ended;

            /// <summary>How many callers wait for the result.</summary>
            public int Waiting { get; set; }

            public CancellationTokenSource Cancellation { get; } = new CancellationTokenSource();

            public TaskCompletionSource<bool> Result { get; } = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
