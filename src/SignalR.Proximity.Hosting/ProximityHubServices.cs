using Microsoft.AspNetCore.SignalR;
using System;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// Gives a Proximity hub the services it runs with, whatever its constructor is.
    /// </summary>
    internal interface IProximityHub
    {
        IServiceProvider? Services { get; set; }

        string Contract { get; }
    }

    internal sealed class ProximityHubServices : IHubFilter
    {
        private readonly ConnectionRegistry _registry;

        private readonly ProximityHubRegistry _hubs;

        public ProximityHubServices(ConnectionRegistry registry, ProximityHubRegistry hubs)
        {
            _registry = registry;
            _hubs = hubs;
        }

        public ValueTask<object?> InvokeMethodAsync(HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
        {
            if (invocationContext.Hub is IProximityHub hub)
                hub.Services = invocationContext.ServiceProvider;
            return next(invocationContext);
        }

        // Here rather than in ProximityHub: a hub of the application may not call the base method.
        public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
        {
            // Those who monitor and manage are neither shown nor cut.
            if (context.Hub is IProximityHub hub and not IAboutConnectionsHub)
                await _registry.OpenedAsync(context.Context, hub.Contract, _hubs.ReadSession);
            try
            {
                await next(context);
            }
            catch
            {
                // SignalR closes the connection without calling OnDisconnectedAsync.
                _registry.Closed(context.Context);
                throw;
            }
        }

        public Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
        {
            _registry.Closed(context.Context);
            return next(context, exception);
        }
    }
}
