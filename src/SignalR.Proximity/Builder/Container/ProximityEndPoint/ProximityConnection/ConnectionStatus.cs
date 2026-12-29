using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    /// <summary>
    /// The state of a connection, and those who follow it. They are called in the background, in the order of the changes.
    /// </summary>
    internal sealed class ConnectionStatus
    {
        private readonly SendQueue _queue;
        private readonly object _lock = new object();
        private readonly List<Subscription> _onConnected = new List<Subscription>();
        private readonly List<Subscription> _onStateChanged = new List<Subscription>();
        private HubConnectionState _state = HubConnectionState.Disconnected;
        private Task _calls = Task.CompletedTask;

        public ConnectionStatus(SendQueue queue) => _queue = queue;

        public HubConnectionState State { get { lock (_lock) return _state; } }

        /// <summary>The connection is ready to use, for the first time or again.</summary>
        public void Connected()
        {
            lock (_lock)
            {
                Change(HubConnectionState.Connected);
                Call(_onConnected, HubConnectionState.Connected);
            }
        }

        public IDisposable OnConnected(Func<Task> callback) => Subscribe(_onConnected, _ => callback());

        public IDisposable OnStateChanged(Func<HubConnectionState, Task> callback) => Subscribe(_onStateChanged, callback);

        private Subscription Subscribe(List<Subscription> subscriptions, Func<HubConnectionState, Task> callback)
        {
            var subscription = new Subscription(callback, s => { lock (_lock) subscriptions.Remove(s); });
            lock (_lock)
                subscriptions.Add(subscription);
            return subscription;
        }

        public void Change(HubConnectionState state)
        {
            lock (_lock)
            {
                if (_state == state)
                    return;
                _state = state;
                Call(_onStateChanged, state);
            }
        }

        private void Call(List<Subscription> subscriptions, HubConnectionState state)
        {
            var called = subscriptions.ToArray();
            if (called.Length > 0)
                _calls = _calls.ContinueWith(_ =>
                {
                    foreach (var subscription in called)
                        _ = CallAsync(subscription, state);
                }, TaskScheduler.Default);
        }

        private async Task CallAsync(Subscription subscription, HubConnectionState state)
        {
            try
            {
                await subscription.CallAsync(state).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _queue.Report($"A subscriber of the connection of {_queue.Contract} failed.", ex);
            }
        }

        private sealed class Subscription : IDisposable
        {
            private readonly Func<HubConnectionState, Task> _callback;
            private readonly Action<Subscription> _remove;
            private volatile bool _disposed;

            public Subscription(Func<HubConnectionState, Task> callback, Action<Subscription> remove)
            {
                _callback = callback;
                _remove = remove;
            }

            public Task CallAsync(HubConnectionState state) => _disposed ? Task.CompletedTask : _callback(state);

            public void Dispose()
            {
                _disposed = true;
                _remove(this);
            }
        }
    }
}
