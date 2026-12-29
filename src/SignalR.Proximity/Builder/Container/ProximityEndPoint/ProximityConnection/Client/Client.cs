using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Reflection;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    internal class Client<TContract> : IClient<TContract>
    {
        private readonly HubConnection _connection;
        private readonly ArgumentFormat _format;
        private readonly IContractDescriptor<TContract> _descriptor;
        public Client(HubConnection cnx, ArgumentFormat format, IContractDescriptor<TContract> descriptor)
        {
            this._format = format;
            this._connection = cnx;
            this._descriptor = descriptor;
        }
        public void Attach<T>(T instance) where T : class, TContract
        {
            foreach (var item in this._descriptor.GetDescription<T>(instance))
            {
                _connection.On(item.Key, _format.GetTypes(item.Method), arguments => ReceiveAsync(instance, item.Method, arguments));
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
            //HubConnection cnx = _connection;
            //foreach (var item in MethodContractDescriptor.Create(instance))
            //    cnx.().On(item.Key, item.GetArgsTypes(), item.ReceiveAsync);
        }


        //void DettachAll()
        //{
            //HubConnection cnx = _connection;
            //foreach (var item in MethodContractDescriptor.Create(instance))
            //    cnx.Remove().On(item.Key, item.GetArgsTypes(), item.ReceiveAsync);
            //cnx.Remove()
        //}


        /// <summary>
        ///     Adds a connection to the specified groups.
        /// </summary>
        /// <param name="groups">
        ///     The groups names.
        /// </param>
        public async Task JoinGroupsAsync(params string[] groups)
        {
            if (groups != null && _connection.State == HubConnectionState.Connected)
                await _connection.InvokeAsync("Interact", new ProximityHubRequest() { Scope = ClientScopeDefinition.JoinGroups(groups) }, Array.Empty<object>());
        }


        /// <summary>
        ///     Removes a connection from the specified groups.
        /// </summary>
        /// <param name="groups">
        ///     The groups names.
        /// </param>
        public async Task QuitGroupsAsync(params string[] groups)
        {
            if (_connection.State == HubConnectionState.Connected)
                await _connection.InvokeAsync("Interact", new ProximityHubRequest() { Scope = ClientScopeDefinition.QuitGroups(groups) }, Array.Empty<object>());

        }

    }
}
