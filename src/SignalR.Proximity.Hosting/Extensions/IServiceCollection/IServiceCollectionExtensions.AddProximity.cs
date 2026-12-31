using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using System;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// Extensions for <see cref="IServiceCollection"/>.
    /// </summary>
    public static partial class IServiceCollectionExtensions
    {
        /// <summary>
        /// Adds Proximity hosting services to the collection, with settings shared by all the contracts.
        /// </summary>
        /// <param name="source">The service collection.</param>
        /// <param name="configure">The settings, such as <c>o =&gt; o.MaxConnectionsPerUser = 100</c>. Several calls add up.</param>
        /// <returns>The service collection.</returns>
        public static IServiceCollection AddProximity(this IServiceCollection source, Action<ProximityHostingOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(configure);
            return source.AddProximity().Configure(configure);
        }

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
            source.TryAddSingleton<ConnectionLimits>();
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
