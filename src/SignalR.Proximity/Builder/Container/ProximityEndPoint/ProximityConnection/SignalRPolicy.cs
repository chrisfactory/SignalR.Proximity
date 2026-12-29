using Microsoft.AspNetCore.SignalR.Client;
using System;

namespace SignalR.Proximity
{
    /// <summary>
    /// The retry policy, as given to SignalR for the cuts. SignalR closes the connection instead of trying again while the <see cref="Connector"/> does it.
    /// </summary>
    internal sealed class SignalRPolicy : IRetryPolicy
    {
        private readonly IRetryPolicy _policy;
        private volatile bool _paused;

        public SignalRPolicy(IRetryPolicy policy) => _policy = policy;

        public bool Paused { get => _paused; set => _paused = value; }

        public TimeSpan? NextRetryDelay(RetryContext retryContext) => _paused ? null : _policy.NextRetryDelay(retryContext);
    }
}
