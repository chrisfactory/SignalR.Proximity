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
    }

    internal sealed class ProximityHubServices : IHubFilter
    {
        public ValueTask<object?> InvokeMethodAsync(HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
        {
            if (invocationContext.Hub is IProximityHub hub)
                hub.Services = invocationContext.ServiceProvider;
            return next(invocationContext);
        }
    }
}
