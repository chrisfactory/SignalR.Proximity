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
        private readonly HubConnection _connection;
        private readonly SendQueue _queue;
        private readonly object _lock = new object();
        private readonly List<Subscription> _onConnected = new List<Subscription>();
        private readonly List<Subscription> _onStateChanged = new List<Subscription>();
        private HubConnectionState _state = HubConnectionState.Disconnected;
        private int _starts;
        private Task _calls = Task.CompletedTask;

        public ConnectionStatus(HubConnection connection, SendQueue queue, JoinedGroups groups)
        {
            _connection = connection;
            _queue = queue;
            // These events may come late: what counts is the connection as it is now.
            connection.Reconnecting += _ =>
            {
                if (connection.State == HubConnectionState.Reconnecting)
                    Change(HubConnectionState.Reconnecting);
                return Task.CompletedTask;
            };
            connection.Reconnected += async _ =>
            {
                await groups.JoinAgainAsync().ConfigureAwait(false);
                lock (_lock)
                {
                    // Cut again meanwhile: the next return tells it.
                    if (connection.State != HubConnectionState.Connected)
                        return;
                    Change(HubConnectionState.Connected);
                    Call(_onConnected, HubConnectionState.Connected);
                }
            };
            connection.Closed += _ =>
            {
                Stopped();
                return Task.CompletedTask;
            };
        }

        public HubConnectionState State { get { lock (_lock) return _state; } }

        /// <summary>A start begins. Several may overlap: each one ends with <see cref="Started"/>.</summary>
        public void Starting()
        {
            lock (_lock)
            {
                _starts++;
                if (_connection.State == HubConnectionState.Disconnected)
                    Change(HubConnectionState.Connecting);
            }
        }

        /// <summary>A start has ended, whatever its result: what counts is the connection as it is now.</summary>
        public void Started()
        {
            lock (_lock)
            {
                _starts--;
                if (_state == HubConnectionState.Connecting && _connection.State == HubConnectionState.Connected)
                {
                    Change(HubConnectionState.Connected);
                    Call(_onConnected, HubConnectionState.Connected);
                }
                else
                    Stopped();
            }
        }

        public void Stopped()
        {
            lock (_lock)
                // A start that is still under way tells how it ends.
                if (_starts == 0 && _connection.State == HubConnectionState.Disconnected)
                    Change(HubConnectionState.Disconnected);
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

        private void Change(HubConnectionState state)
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
