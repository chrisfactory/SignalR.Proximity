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
        private readonly JoinedGroups _groups;
        private readonly ArgumentFormat _format;
        private readonly SendQueue _queue;
        private readonly IContractDescriptor<TContract> _descriptor;
        private readonly Dictionary<object, List<IDisposable>> _attached = new Dictionary<object, List<IDisposable>>(ReferenceEqualityComparer.Instance);

        public Client(HubConnection cnx, JoinedGroups groups, ArgumentFormat format, SendQueue queue, IContractDescriptor<TContract> descriptor)
        {
            this._groups = groups;
            this._format = format;
            this._queue = queue;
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
            try
            {
                method.Invoke(instance, BindingFlags.DoNotWrapExceptions, null, _format.Read<TContract>(method, arguments), null);
            }
            catch (Exception ex)
            {
                // SignalR would only tell it to its own logger, which a connection does not have by default.
                _queue.Report($"A receiver of {_queue.Contract} failed on {method.Name}.", ex);
            }
        }
#pragma warning restore CS1998

        public void Detach<T>(T instance) where T : class, TContract
        {
            ArgumentNullException.ThrowIfNull(instance);
            List<IDisposable>? subscriptions;
            lock (_attached)
                _attached.Remove(instance, out subscriptions);
            if (subscriptions != null)
                foreach (var subscription in subscriptions)
                    subscription.Dispose();
        }

        public Task JoinGroupsAsync(params string[] groups) => _groups.JoinAsync(groups);

        public Task QuitGroupsAsync(params string[] groups) => _groups.QuitAsync(groups);
    }
}
