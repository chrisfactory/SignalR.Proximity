using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.SignalR;
using System;

namespace SignalR.Proximity.Hosting
{
    internal static class HubCallerContextExtensions
    {
        /// <summary>Calls once or twice when the connection has ended, even if OnDisconnectedAsync is never called.</summary>
        public static void OnEnded(this HubCallerContext context, Action callback)
        {
            context.ConnectionAborted.Register(callback);
            // SignalR stops following the connection when a filter of the application fails.
            context.Features.Get<IConnectionLifetimeFeature>()?.ConnectionClosed.Register(callback);
        }

        /// <summary>Closes the connection, and lets the client come back.</summary>
        public static void Close(this HubCallerContext context)
        {
            // Abort tells the client not to come back.
            if (context.Features.Get<IConnectionLifetimeNotificationFeature>() is { } lifetime)
                lifetime.RequestClose();
            else
                context.Abort();
        }
    }
}
