using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    /// <summary>
    /// The calls of which only the latest matters: one leaves at once, then no more than one per delay, and the last one always leaves.
    /// </summary>
    /// <remarks>
    /// A call replaces the one that waits for the same targets, with the same method and the same key. While the connection is being made or comes back,
    /// it waits; one that was under way during a cut leaves again, unless a newer one has replaced it.
    /// </remarks>
    internal sealed class LatestCalls
    {
        /// <summary>SignalR tells the end of a call a little before the cut that ended it.</summary>
        private static readonly TimeSpan TimeToNoticeACut = TimeSpan.FromSeconds(1);

        private readonly object _lock = new object();
        private readonly Dictionary<string, Dictionary<(string Method, string? Key), Slot>> _targets = new Dictionary<string, Dictionary<(string, string?), Slot>>();
        private readonly SendQueue _queue;
        private readonly ConnectionStatus _status;
        private volatile int _count;

        public LatestCalls(SendQueue queue, ConnectionStatus status)
        {
            _queue = queue;
            _status = status;
            status.OnStateChanged(_ =>
            {
                Observe();
                return Task.CompletedTask;
            });
        }

        /// <summary>Sends a call, now or later: the function runs again after a cut.</summary>
        public void Add(NotifierScopeDefinition scope, string method, string? key, TimeSpan delay, Func<Task> send)
        {
            var call = new Call(SendQueue.InCurrentContext(send));
            var target = Name(scope);
            lock (_lock)
            {
                if (!_targets.TryGetValue(target, out var slots))
                    _targets.Add(target, slots = new Dictionary<(string, string?), Slot>());
                if (!slots.TryGetValue((method, key), out var slot))
                {
                    if (_count >= SendQueue.Capacity)
                    {
                        if (slots.Count == 0)
                            _targets.Remove(target);
                        // Too many to remember: this one leaves as any other.
                        _queue.Post(send);
                        return;
                    }
                    _count++;
                    slot = new Slot(target, method, key, Elapsed);
                    slots.Add((method, key), slot);
                }
                // A newer call replaces it, but a refusal must be told.
                if (slot.Waiting is { Error: HubException refusal } replaced && HasFailedHere(replaced))
                    _queue.Report(refusal);
                slot.Delay = delay;
                slot.Latest = call;
                slot.Waiting = call;
                Advance(slot);
            }
        }

        /// <summary>Does something once what waits for the same targets is in the queue: an ordinary message does not overtake it.</summary>
        public T After<T>(NotifierScopeDefinition scope, Func<T> action)
        {
            if (_count == 0)
                return action();
            lock (_lock)
            {
                // Without waiting for the state to be Connected: SignalR may already be, and the message would then be the first one.
                if (_targets.TryGetValue(Name(scope), out var slots))
                    foreach (var slot in slots.Values)
                        if (slot.Waiting is { } call && !HasFailedHere(call))
                            Send(slot, call);
                return action();
            }
        }

        /// <summary>Puts everything that waits in the queue, even without a connection: the errors then say what is lost.</summary>
        public void SendAll()
        {
            lock (_lock)
                foreach (var slot in _targets.Values.SelectMany(s => s.Values))
                    SendOrGiveUp(slot);
        }

        private bool CanSend => _status.State is HubConnectionState.Connected or HubConnectionState.Disconnected;

        private void Observe()
        {
            lock (_lock)
                foreach (var slot in _targets.Values.SelectMany(s => s.Values).ToArray())
                    Advance(slot);
        }

        private void Elapsed(Slot slot)
        {
            lock (_lock)
            {
                slot.IsPaused = false;
                Advance(slot);
            }
        }

        // Under the lock, as all that follows.
        private void Advance(Slot slot)
        {
            // Nothing to spare: the errors are told, and the next connection starts anew.
            if (_status.State == HubConnectionState.Disconnected)
                slot.IsPaused = false;
            // One at a time: when the server is slow, calls are replaced rather than piled up.
            if (slot.IsPaused || slot.UnderWay > 0)
                return;
            if (slot.Waiting == null)
            {
                Remove(slot);
                return;
            }
            // Else a change of state comes here again.
            if (CanSend)
            {
                SendOrGiveUp(slot);
                Pause(slot, slot.Delay);
            }
        }

        private void SendOrGiveUp(Slot slot)
        {
            if (slot.Waiting is not { } call)
                return;
            if (!HasFailedHere(call))
            {
                Send(slot, call);
                return;
            }
            slot.Waiting = null;
            _queue.Report(call.Error!);
        }

        /// <summary>There was no cut since, or it is not known yet: the call would fail again.</summary>
        private bool HasFailedHere(Call call) => call.Error != null && call.Connection == _status.Connections && _status.State == HubConnectionState.Connected;

        private void Send(Slot slot, Call call)
        {
            slot.Waiting = null;
            call.Connection = _status.Connections;
            slot.UnderWay++;
            // Waits for its turn when the queue is full.
            _ = _queue.SendAsync(() => SendAsync(slot, call));
        }

        private async Task SendAsync(Slot slot, Call call)
        {
            Exception? error = null;
            try
            {
                await call.Send().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                error = ex;
            }
            lock (_lock)
            {
                slot.UnderWay--;
                // SignalR also gives a HubException when the server closes the connection with an error: only the next states tell a refusal from a cut.
                if (error != null && (_status.State == HubConnectionState.Disconnected || (error is HubException && slot.Latest != call)))
                    _queue.Report(error);
                else if (error != null && slot.Latest == call)
                {
                    call.Error = error;
                    slot.Waiting = call;
                    Pause(slot, slot.Delay > TimeToNoticeACut ? slot.Delay : TimeToNoticeACut);
                }
                Advance(slot);
            }
        }

        private static void Pause(Slot slot, TimeSpan delay)
        {
            slot.IsPaused = true;
            slot.Timer.Change(delay, Timeout.InfiniteTimeSpan);
        }

        private void Remove(Slot slot)
        {
            // Its timer may have elapsed just as it was removed.
            if (!_targets.TryGetValue(slot.Target, out var slots) || slots.GetValueOrDefault((slot.Method, slot.Key)) != slot)
                return;
            slots.Remove((slot.Method, slot.Key));
            if (slots.Count == 0)
                _targets.Remove(slot.Target);
            _count--;
            slot.Timer.Dispose();
        }

        /// <summary>The same for the same targets, in any order.</summary>
        private static string Name(NotifierScopeDefinition scope)
        {
            var arguments = (scope.Arguments ?? Array.Empty<string>()).Distinct().OrderBy(a => a, StringComparer.Ordinal).Prepend(scope.Argument).Select(a => $"{a?.Length}:{a}");
            return $"{scope.Request} {string.Concat(arguments)}";
        }

        private sealed class Call
        {
            public Call(Func<Task> send) => Send = send;

            public Func<Task> Send { get; }

            /// <summary>Of the last attempt, which may have failed because of a cut.</summary>
            public Exception? Error { get; set; }

            /// <summary>The connection of the last attempt.</summary>
            public int Connection { get; set; }
        }

        private sealed class Slot
        {
            public Slot(string target, string method, string? key, Action<Slot> elapsed)
            {
                Target = target;
                Method = method;
                Key = key;
                // Without the context of the caller, which has nothing to do with the next calls.
                var flows = !ExecutionContext.IsFlowSuppressed();
                if (flows)
                    ExecutionContext.SuppressFlow();
                Timer = new Timer(_ => elapsed(this));
                if (flows)
                    ExecutionContext.RestoreFlow();
            }

            public string Target { get; }

            public string Method { get; }

            public string? Key { get; }

            public Timer Timer { get; }

            public TimeSpan Delay { get; set; }

            /// <summary>The newest call, sent or not.</summary>
            public Call? Latest { get; set; }

            public Call? Waiting { get; set; }

            public bool IsPaused { get; set; }

            public int UnderWay { get; set; }
        }
    }
}
