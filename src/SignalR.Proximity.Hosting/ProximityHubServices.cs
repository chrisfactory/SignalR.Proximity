using Microsoft.AspNetCore.Http;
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

        private readonly ConnectionLimits _limits;

        public ProximityHubServices(ConnectionRegistry registry, ProximityHubRegistry hubs, ConnectionLimits limits)
        {
            _registry = registry;
            _hubs = hubs;
            _limits = limits;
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
            if (context.Hub is IProximityHub)
                KeepPlace(context.Context);
            // Those who monitor and manage are neither shown nor cut.
            if (context.Hub is IProximityHub hub and not IAboutConnectionsHub)
                await _registry.OpenedAsync(context.Context, hub.Contract);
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

        /// <summary>With long polling, no request lasts as long as the connection: the hub keeps its place.</summary>
        private void KeepPlace(HubCallerContext context)
        {
            if (context.Features.Get<LocalParticipant>() != null || string.IsNullOrEmpty(context.UserIdentifier) || context.GetHttpContext() is not { } request
                || request.GetEndpoint()?.Metadata.GetMetadata<ProximityHubOptions>() is not { LimitsConnections: true } options)
                return;
            var place = _limits.Enter(context.UserIdentifier, request, options) ?? throw new HubException("This user has too many connections.");
            context.OnEnded(place.Dispose);
        }

        public Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
        {
            _registry.Closed(context.Context);
            return next(context, exception);
        }
    }
}
