using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;
using System;

namespace SignalR.Proximity
{
    /// <summary>
    /// Replaces the network between a connection and its hub.
    /// </summary>
    internal interface IConnectionTransport
    {
        void Configure<TContract>(IHubConnectionBuilder builder, string pattern, Action<HttpConnectionOptions> configureHttpConnection);
    }

    /// <summary>
    /// The hub cannot be reached because of the way the program is written: trying again is useless.
    /// </summary>
    internal sealed class HubNotMappedException : InvalidOperationException
    {
        public HubNotMappedException(string message) : base(message) { }
    }
}
