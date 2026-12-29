using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    internal class Notifier<TContract> : INotifier<TContract>
    {
        private readonly HubConnection _connection;
        private readonly SendQueue _queue;
        private readonly ArgumentFormat _format;

        public Notifier(HubConnection cnx, SendQueue queue, ArgumentFormat format)
        {
            this._queue = queue;
            this._format = format;
            this._connection = cnx;
        }

        public INotifierCaller<TContract> CreateCaller(NotifierScopeDefinition scope)
        {
            return new Caller(_connection, _queue, _format, scope);
        }

        private class Caller : INotifierCaller<TContract>
        {
            private readonly HubConnection _connection;
            private readonly SendQueue _queue;
            private readonly ArgumentFormat _format;
            private readonly NotifierScopeDefinition _scope;

            public Caller(HubConnection connection, SendQueue queue, ArgumentFormat format, NotifierScopeDefinition scope)
            {
                this._queue = queue;
                this._format = format;
                this._connection = connection;
                this._scope = scope;
            }

            public Task NotifyAsync(Action<TContract> action)
            {
                // Recorded now, and not when it leaves: the caller may change its objects afterwards.
                Post(ContractCall.Record(action, _format.Write<TContract>));
                return Task.CompletedTask;
            }

            public async Task NotifyAsync(Func<TContract, Task> action) => Post(await ContractCall.RecordAsync(action, _format.Write<TContract>).ConfigureAwait(false));

            public async Task NotifyAndWaitAsync(Action<TContract> action) => await PostAndWaitAsync(ContractCall.Record(action, _format.Write<TContract>)).ConfigureAwait(false);

            public async Task NotifyAndWaitAsync(Func<TContract, Task> action) =>
                await PostAndWaitAsync(await ContractCall.RecordAsync(action, _format.Write<TContract>).ConfigureAwait(false)).ConfigureAwait(false);

            private void Post(ContractCall.Recording recording)
            {
                if (recording.Error != null)
                    _queue.Report(recording.Error);
                else
                    _queue.Post(() => SendAsync(recording.Calls));
            }

            private Task PostAndWaitAsync(ContractCall.Recording recording)
            {
                if (recording.Error != null)
                    ExceptionDispatchInfo.Throw(recording.Error);
                return _queue.SendAsync(() => SendAsync(recording.Calls));
            }

            private async Task SendAsync(IReadOnlyList<ContractCall> calls)
            {
                // One at a time: the next call leaves once the server has processed the previous one.
                foreach (var call in calls)
                    await _connection.InvokeAsync("Interact", new ProximityHubRequest() { Argument = call.Key, Scope = _scope }, call.Arguments).ConfigureAwait(false);
            }
        }
    }
}
