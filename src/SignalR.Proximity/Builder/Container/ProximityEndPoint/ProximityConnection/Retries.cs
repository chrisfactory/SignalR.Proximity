using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Net;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    /// <summary>
    /// Chooses the next attempt of a connection: the retry policy, and what to do when the server refuses.
    /// SignalR asks it after a cut, the <see cref="Connector"/> for the attempts it makes itself.
    /// </summary>
    internal sealed class Retries : IRetryPolicy
    {
        private readonly IRetryPolicy _policy;
        private readonly ConnectionStatus _status;
        private volatile bool _paused;
        private volatile bool _isReturning;
        private bool _wasConnected;
        private bool _toldRefused;
        private bool _toldMissing;
        private bool _toldNotOpened;
        private bool _toldToken;
        private volatile Exception? _tokenError;
        private bool _unauthorized;

        public Retries(IRetryPolicy policy, ConnectionStatus status)
        {
            _policy = policy;
            _status = status;
        }

        /// <summary>SignalR closes the connection instead of trying again while the <see cref="Connector"/> does it.</summary>
        public bool Paused { get => _paused; set => _paused = value; }

        /// <summary>SignalR is bringing the connection back after a cut, and has not been told to give up.</summary>
        public bool IsReturning { get => _isReturning; set => _isReturning = value; }

        /// <summary>A start, or a cut.</summary>
        public void Begin() => _toldRefused = _toldMissing = _toldNotOpened = _toldToken = _unauthorized = false;

        /// <summary>The attempts end with a refusal, which the application already knows.</summary>
        public bool Told(Exception? error) => _toldRefused && ConnectionRefusal.Of(error) != null;

        public void Connected() => _wasConnected = true;

        /// <summary>The server accepted an attempt, then its hub failed, or did not answer. Nothing else would tell it.</summary>
        public void NotOpened(Exception error) => Report(ref _toldNotOpened, "The server accepts the connection of {0}, but it could not be opened by its hub.", error);

        /// <summary>The application gives the token itself: its error is not an answer of the hub, whatever it looks like.</summary>
        public Func<Task<string?>> Watch(Func<Task<string?>> getToken) => async () =>
        {
            _tokenError = null;
            try
            {
                return await getToken().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _tokenError = ex;
                throw;
            }
        };

        private void Report(ref bool told, string message, Exception error)
        {
            if (!told)
                _status.Report(message, error);
            told = true;
        }

        TimeSpan? IRetryPolicy.NextRetryDelay(RetryContext retryContext)
        {
            if (_paused)
                return null;
            // At first, this is the reason of the cut, not the answer to an attempt.
            if (retryContext.PreviousRetryCount == 0)
                Begin();
            var delay = retryContext.PreviousRetryCount == 0 ? _policy.NextRetryDelay(retryContext) : Next(retryContext, isStart: false);
            _isReturning = delay != null;
            return delay;
        }

        /// <summary>The delay before the next attempt, null to give up.</summary>
        public TimeSpan? Next(RetryContext context, bool isStart)
        {
            if (_tokenError is { } tokenError)
            {
                _tokenError = null;
                Report(ref _toldToken, "The connection of {0} could not obtain its access token.", tokenError);
                return _policy.NextRetryDelay(context);
            }
            var refusal = ConnectionRefusal.Of(context.RetryReason);
            if (refusal == null)
                return _policy.NextRetryDelay(context);
            // The hub was there: the server is being replaced.
            if (refusal.StatusCode == HttpStatusCode.NotFound && _wasConnected)
            {
                Report(ref _toldMissing, "The server does not find the hub of {0}.", refusal.Error);
                return _policy.NextRetryDelay(context);
            }
            if (_policy is KeepConnectedPolicy)
            {
                // A session renewed by the application may arrive just after the cut: one more attempt.
                if (!isStart && refusal.StatusCode == HttpStatusCode.Unauthorized && !_unauthorized)
                {
                    _unauthorized = true;
                    return _policy.NextRetryDelay(context);
                }
                _status.Refused(refusal, isLast: true);
                _toldRefused = true;
                return null;
            }
            var delay = _policy.NextRetryDelay(context);
            if (!_toldRefused)
                _status.Refused(refusal, isLast: delay == null);
            _toldRefused = true;
            return delay;
        }
    }
}
