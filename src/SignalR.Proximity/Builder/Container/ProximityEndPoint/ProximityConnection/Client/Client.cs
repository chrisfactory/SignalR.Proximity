using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    internal class Client<TContract> : IClient<TContract>
    {
        private readonly HubConnection _connection;
        private readonly SendQueue _queue;
        private readonly ArgumentFormat _format;
        private readonly IContractDescriptor<TContract> _descriptor;
        private readonly Dictionary<object, List<IDisposable>> _attached = new Dictionary<object, List<IDisposable>>(ReferenceEqualityComparer.Instance);

        public Client(HubConnection cnx, SendQueue queue, ArgumentFormat format, IContractDescriptor<TContract> descriptor)
        {
            this._queue = queue;
            this._format = format;
            this._connection = cnx;
            this._descriptor = descriptor;
        }

        public void Attach<T>(T instance) where T : class, TContract
        {
            ArgumentNullException.ThrowIfNull(instance);
            lock (_attached)
            {
                if (_attached.ContainsKey(instance))
                    return;

                var subscriptions = new List<IDisposable>();
                foreach (var item in this._descriptor.GetDescription<T>(instance))
                {
                    subscriptions.Add(_connection.On(item.Key, _format.GetTypes(item.Method), arguments => ReceiveAsync(instance, item.Method, arguments)));
                }
                _attached.Add(instance, subscriptions);
            }
        }

        // Asynchronous so that the sender does not outlive the call.
#pragma warning disable CS1998
        private async Task ReceiveAsync(object instance, MethodInfo method, object?[] arguments)
        {
            // Local connections get the sender after the arguments. Without one, forget what the context of the connection may contain.
            ProximitySender.Current = arguments.Length > 0 ? arguments[arguments.Length - 1] as ProximitySender : null;
            method.Invoke(instance, _format.Read<TContract>(method, arguments));
        }
#pragma warning restore CS1998

        public void Dettach<T>(T instance) where T : class, TContract
        {
            ArgumentNullException.ThrowIfNull(instance);
            List<IDisposable>? subscriptions;
            lock (_attached)
                _attached.Remove(instance, out subscriptions);
            if (subscriptions != null)
                foreach (var subscription in subscriptions)
                    subscription.Dispose();
        }

        public Task JoinGroupsAsync(params string[] groups) => InteractAsync(ClientScopeDefinition.JoinGroups(groups));

        public Task QuitGroupsAsync(params string[] groups) => InteractAsync(ClientScopeDefinition.QuitGroups(groups));

        // In the queue, so as not to overtake a notification sent before.
        private Task InteractAsync(ClientScopeDefinition scope) =>
            _queue.SendAsync(() => _connection.InvokeAsync("Interact", new ProximityHubRequest() { Scope = scope }, Array.Empty<object>()));
    }
}
