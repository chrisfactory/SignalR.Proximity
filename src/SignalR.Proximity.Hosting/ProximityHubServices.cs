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

        public ProximityHubServices(ConnectionRegistry registry) => _registry = registry;

        public ValueTask<object?> InvokeMethodAsync(HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
        {
            if (invocationContext.Hub is IProximityHub hub)
                hub.Services = invocationContext.ServiceProvider;
            return next(invocationContext);
        }

        // Here rather than in ProximityHub: a hub of the application may not call the base method.
        public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
        {
            // The connections to the hub that cuts are not cut: they see what it does.
            if (context.Hub is IProximityHub hub and not ConnectionsHub)
                _registry.Opened(context.Context, hub.Contract);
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
