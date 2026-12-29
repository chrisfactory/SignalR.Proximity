using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Net;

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
        private bool _wasConnected;
        private bool _toldRefused;
        private bool _toldMissing;
        private bool _unauthorized;

        public Retries(IRetryPolicy policy, ConnectionStatus status)
        {
            _policy = policy;
            _status = status;
        }

        /// <summary>SignalR closes the connection instead of trying again while the <see cref="Connector"/> does it.</summary>
        public bool Paused { get => _paused; set => _paused = value; }

        /// <summary>A start, or a cut.</summary>
        public void Begin() => _toldRefused = _toldMissing = _unauthorized = false;

        public void Connected() => _wasConnected = true;

        TimeSpan? IRetryPolicy.NextRetryDelay(RetryContext retryContext)
        {
            if (_paused)
                return null;
            if (retryContext.PreviousRetryCount > 0)
                return Next(retryContext, isStart: false);
            // This is the reason of the cut, not the answer to an attempt.
            Begin();
            return _policy.NextRetryDelay(retryContext);
        }

        /// <summary>The delay before the next attempt, null to give up.</summary>
        public TimeSpan? Next(RetryContext context, bool isStart)
        {
            var refusal = ConnectionRefusal.Of(context.RetryReason);
            if (refusal == null)
                return _policy.NextRetryDelay(context);
            // The hub was there: the server is being replaced.
            if (refusal.StatusCode == HttpStatusCode.NotFound && _wasConnected)
            {
                if (!_toldMissing)
                    _status.Missing(refusal.Error);
                _toldMissing = true;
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
