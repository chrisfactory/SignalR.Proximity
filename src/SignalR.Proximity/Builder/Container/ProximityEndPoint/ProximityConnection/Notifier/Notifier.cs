using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Reflection;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    internal class Notifier<TContract> : INotifier<TContract>
    {
        private readonly HubConnection _connection;
        private readonly ArgumentFormat _format;
        public Notifier(HubConnection cnx, ArgumentFormat format)
        {
            this._format = format;
            this._connection = cnx;
        }

        public INotifierCaller<TContract> CreateCaller(NotifierScopeDefinition scope)
        {
            return new Caller(_connection, _format, scope);
        }

        private class Caller : INotifierCaller<TContract>
        {
            private readonly HubConnection _connection;
            private readonly ArgumentFormat _format;
            private readonly NotifierScopeDefinition _scope;

            public Caller(HubConnection connection, ArgumentFormat format, NotifierScopeDefinition scope)
            {
                this._format = format;
                this._connection = connection;
                this._scope = scope;
            }

            public Task NotifyAsync(Action<TContract> action)
            {
                var proxy = DispatchProxy.Create<TContract, NotifierDispatchProxy>();
                (proxy as NotifierDispatchProxy)?.Attach(_connection, _scope, _format.Write<TContract>);
                action?.Invoke(proxy);

                return Task.CompletedTask;
            }
        }
    }
}
