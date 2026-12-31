using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// Extensions for <see cref="IServiceCollection"/>.
    /// </summary>
    public static partial class IServiceCollectionExtensions
    {
        /// <summary>
        /// Adds Proximity hosting services to the collection.
        /// </summary>
        /// <param name="source">The service collection.</param>
        /// <returns>The service collection.</returns>
        public static IServiceCollection AddProximity(this IServiceCollection source)
        {
            source.TryAddTransient(typeof(IProximityHubBuilder<,>), typeof(ProximityHubBuilder<,>));
            source.TryAddSingleton<ProximityHubRegistry>();
            source.Configure<HubOptions>(o => o.AddFilter<ProximityHubServices>());
            source.TryAddSingleton<ProximityHubServices>();
            source.TryAddSingleton<MonitoringFeed>();
            source.TryAddSingleton<RecentCuts>();
            source.TryAddSingleton<ConnectionRegistry>();
            source.TryAddEnumerable(ServiceDescriptor.Singleton<IStartupFilter, RequestStartFilter>());
            source.TryAddEnumerable(ServiceDescriptor.Singleton<MatcherPolicy, EndpointGuard>());
            source.TryAddSingleton<LocalConnections>();
            source.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, LocalConnections>(p => p.GetRequiredService<LocalConnections>()));
            source.TryAddSingleton<ServerCuts>();
            source.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ServerCuts>(p => p.GetRequiredService<ServerCuts>()));
            return source;
        }
    }
}
