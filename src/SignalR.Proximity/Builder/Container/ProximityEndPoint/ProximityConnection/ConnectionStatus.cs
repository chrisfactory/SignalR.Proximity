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
        private readonly List<Subscription<HubConnectionState>> _onConnected = new List<Subscription<HubConnectionState>>();
        private readonly List<Subscription<HubConnectionState>> _onStateChanged = new List<Subscription<HubConnectionState>>();
        private readonly List<Subscription<ConnectionRefusal>> _onRefused = new List<Subscription<ConnectionRefusal>>();
        private ConnectionRefusal? _lastRefusal;
        private HubConnectionState _state = HubConnectionState.Disconnected;
        private int _connections;
        private Task _calls = Task.CompletedTask;

        public ConnectionStatus(SendQueue queue) => _queue = queue;

        public HubConnectionState State { get { lock (_lock) return _state; } }

        /// <summary>The connection is ready to use, for the first time or again.</summary>
        /// <summary>How many times the connection was made: another number tells that there was a cut. The callbacks may come late, this does not.</summary>
        public int Connections { get { lock (_lock) return _connections; } }

        public void Connected()
        {
            lock (_lock)
            {
                _connections++;
                Change(HubConnectionState.Connected);
                Call(_onConnected, HubConnectionState.Connected);
            }
        }

        /// <summary>The server does not accept the connection.</summary>
        /// <param name="refusal">The answer of the server.</param>
        /// <param name="isLast">The attempts end: it is told once the connection is disconnected, so that the application may start it again at once.</param>
        public void Refused(ConnectionRefusal refusal, bool isLast)
        {
            lock (_lock)
                if (isLast)
                    _lastRefusal = refusal;
                else
                    Tell(refusal);
        }

        /// <param name="message">Where {0} is the contract.</param>
        /// <param name="error">The reason.</param>
        public void Report(string message, Exception error) => _queue.Report(string.Format(message, _queue.Contract), error);

        private void Tell(ConnectionRefusal refusal)
        {
            if (_onRefused.Count > 0)
                Call(_onRefused, refusal);
            else
                _queue.Report($"The server refuses the connection of {_queue.Contract}.", refusal.Error);
        }

        public IDisposable OnRefused(Func<ConnectionRefusal, Task> callback) => Subscribe(_onRefused, callback);

        public IDisposable OnConnected(Func<Task> callback) => Subscribe(_onConnected, _ => callback());

        public IDisposable OnStateChanged(Func<HubConnectionState, Task> callback) => Subscribe(_onStateChanged, callback);

        private Subscription<T> Subscribe<T>(List<Subscription<T>> subscriptions, Func<T, Task> callback)
        {
            var subscription = new Subscription<T>(callback, s => { lock (_lock) subscriptions.Remove(s); });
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
                if (state == HubConnectionState.Disconnected && _lastRefusal is { } refusal)
                {
                    _lastRefusal = null;
                    Tell(refusal);
                }
            }
        }

        private void Call<T>(List<Subscription<T>> subscriptions, T value)
        {
            var called = subscriptions.ToArray();
            if (called.Length > 0)
                _calls = _calls.ContinueWith(_ =>
                {
                    foreach (var subscription in called)
                        _ = CallAsync(subscription, value);
                }, TaskScheduler.Default);
        }

        private async Task CallAsync<T>(Subscription<T> subscription, T value)
        {
            try
            {
                await subscription.CallAsync(value).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _queue.Report($"A subscriber of the connection of {_queue.Contract} failed.", ex);
            }
        }

        private sealed class Subscription<T> : IDisposable
        {
            private readonly Func<T, Task> _callback;
            private readonly Action<Subscription<T>> _remove;
            private volatile bool _disposed;

            public Subscription(Func<T, Task> callback, Action<Subscription<T>> remove)
            {
                _callback = callback;
                _remove = remove;
            }

            public Task CallAsync(T value) => _disposed ? Task.CompletedTask : _callback(value);

            public void Dispose()
            {
                _disposed = true;
                _remove(this);
            }
        }
    }
}
