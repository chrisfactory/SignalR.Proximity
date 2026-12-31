using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    internal class Notifier<TContract> : INotifier<TContract>
    {
        private readonly HubConnection _connection;
        private readonly SendQueue _queue;
        private readonly LatestCalls _latest;
        private readonly ArgumentFormat _format;

        public Notifier(HubConnection cnx, SendQueue queue, LatestCalls latest, ArgumentFormat format)
        {
            this._queue = queue;
            this._latest = latest;
            this._format = format;
            this._connection = cnx;
        }

        public INotifierCaller<TContract> CreateCaller(NotifierScopeDefinition scope)
        {
            return new Caller(this, scope);
        }

        private class Caller : INotifierCaller<TContract>
        {
            private readonly Notifier<TContract> _notifier;
            private readonly NotifierScopeDefinition _scope;
            private readonly TimeSpan? _delay;
            private readonly string? _key;

            public Caller(Notifier<TContract> notifier, NotifierScopeDefinition scope, TimeSpan? delay = null, string? key = null)
            {
                this._notifier = notifier;
                this._scope = scope;
                this._delay = delay;
                this._key = key;
            }

            public INotifierCaller<TContract> AtMostEvery(TimeSpan delay, string? key = null)
            {
                ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(delay, TimeSpan.Zero);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(delay, TimeSpan.FromDays(24));
                return new Caller(_notifier, _scope, delay, key);
            }

            public Task NotifyAsync(Action<TContract> action)
            {
                // Recorded now, and not when it leaves: the caller may change its objects afterwards.
                Post(ContractCall.Record(action, Format.Write<TContract>));
                return Task.CompletedTask;
            }

            public async Task NotifyAsync(Func<TContract, Task> action) => Post(await ContractCall.RecordAsync(action, Format.Write<TContract>).ConfigureAwait(false));

            public async Task NotifyAndWaitAsync(Action<TContract> action)
            {
                RefuseToWait();
                await PostAndWaitAsync(ContractCall.Record(action, Format.Write<TContract>)).ConfigureAwait(false);
            }

            public async Task NotifyAndWaitAsync(Func<TContract, Task> action)
            {
                RefuseToWait();
                await PostAndWaitAsync(await ContractCall.RecordAsync(action, Format.Write<TContract>).ConfigureAwait(false)).ConfigureAwait(false);
            }

            private void RefuseToWait()
            {
                if (_delay != null)
                    throw new NotSupportedException("NotifyAndWaitAsync does not go with AtMostEvery: a call that a newer one replaces has no result. Use NotifyAsync.");
            }

            private void Post(ContractCall.Recording recording)
            {
                if (recording.Error != null)
                    Queue.Report(recording.Error);
                else if (_delay is { } delay)
                    foreach (var call in recording.Calls)
                        _notifier._latest.Add(_scope, call.Key, _key, delay, () => SendAsync(call));
                else
                    _notifier._latest.After(_scope, () =>
                    {
                        Queue.Post(() => SendAndReportAsync(recording.Calls));
                        return true;
                    });
            }

            private Task PostAndWaitAsync(ContractCall.Recording recording)
            {
                if (recording.Error != null)
                    ExceptionDispatchInfo.Throw(recording.Error);
                return _notifier._latest.After(_scope, () => Queue.SendAsync(() => Task.WhenAll(Send(recording.Calls))));
            }

            /// <summary>Nobody awaits these calls: each one that fails is told.</summary>
            private async Task SendAndReportAsync(IReadOnlyList<ContractCall> calls)
            {
                foreach (var sent in Send(calls))
                    try
                    {
                        await sent.ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        Queue.Report(ex);
                    }
            }

            // Together, in their order: see SendQueue.
            private Task[] Send(IReadOnlyList<ContractCall> calls) =>
                [.. calls.Select(SendAsync)];

            private Task SendAsync(ContractCall call) =>
                _notifier._connection.InvokeAsync("Interact", new ProximityHubRequest() { Argument = call.Key, Scope = _scope }, call.Arguments);

            private SendQueue Queue => _notifier._queue;

            private ArgumentFormat Format => _notifier._format;
        }
    }
}
