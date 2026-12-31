using Microsoft.AspNetCore.Http.Connections.Client;
using System;

namespace SignalR.Proximity
{
    /// <summary>
    /// A server that hosts the hubs of contracts, or this very program.
    /// </summary>
    public interface IProximityEndPoint
    {
        /// <summary>
        /// Opens a contract. The connection still has to be started.
        /// </summary>
        /// <typeparam name="TContract">The contract type.</typeparam>
        /// <param name="configureHttpConnection">Configures the HTTP options of this connection, after those of the end point.</param>
        /// <returns>The connection.</returns>
        IConnection<TContract> Connect<TContract>(Action<HttpConnectionOptions>? configureHttpConnection = null);
    }
}
