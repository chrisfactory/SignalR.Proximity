using Microsoft.AspNetCore.SignalR.Client;
using System;

namespace SignalR.Proximity
{
    /// <summary>
    /// Never gives up on an absent server. The delay grows, and differs from client to client so that they do not all come back at once.
    /// </summary>
    internal sealed class KeepConnectedPolicy : IRetryPolicy
    {
        private readonly TimeSpan _maxDelay;

        public KeepConnectedPolicy(TimeSpan maxDelay) => _maxDelay = maxDelay;

        public TimeSpan? NextRetryDelay(RetryContext retryContext) =>
            TimeSpan.FromMilliseconds(Math.Min(_maxDelay.TotalMilliseconds, 1000 * Math.Pow(2, retryContext.PreviousRetryCount)) * (0.5 + Random.Shared.NextDouble() / 2));
    }
}
