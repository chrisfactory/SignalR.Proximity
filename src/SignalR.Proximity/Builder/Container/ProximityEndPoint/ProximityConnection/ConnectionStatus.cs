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

        public void Starting() => Change(HubConnectionState.Connecting);

        public void Started()
        {
            lock (_lock)
            {
                // Two starts at once, or already cut.
                if (_state != HubConnectionState.Connecting)
                    return;
                if (_connection.State != HubConnectionState.Connected)
                {
                    Change(_connection.State);
                    return;
                }
                Change(HubConnectionState.Connected);
                Call(_onConnected, HubConnectionState.Connected);
            }
        }

        public void NotStarted()
        {
            if (_connection.State == HubConnectionState.Disconnected)
                Change(HubConnectionState.Disconnected);
        }

        public void Stopped()
        {
            lock (_lock)
                // A new start may already be under way: it tells how it ends.
                if (_state != HubConnectionState.Connecting && _connection.State == HubConnectionState.Disconnected)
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
                _queue.Report(new InvalidOperationException("A subscriber of the connection failed.", ex));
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
