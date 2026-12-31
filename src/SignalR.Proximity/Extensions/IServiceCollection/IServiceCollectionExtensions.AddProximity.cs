using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System;

namespace SignalR.Proximity
{
    /// <summary>
    /// Extensions for <see cref="IServiceCollection"/>.
    /// </summary>
    public static partial class IServiceCollectionExtensions
    {
        /// <summary>
        /// Adds the end points of the application: <see cref="IProximityEndPointProvider"/> gives them all, <see cref="IProximityEndPoint"/> is the default one.
        /// Called several times, as by several modules, the end points add up.
        /// </summary>
        /// <param name="source">The service collection.</param>
        /// <param name="configure">Adds the end points. It receives the services of the application, and runs when an end point is first needed.</param>
        /// <returns>The service collection.</returns>
        public static IServiceCollection AddProximity(this IServiceCollection source, Action<IServiceProvider, IProximityBuilder> configure)
        {
            source.TryAddSingleton<IProximityBuilder, ProximityBuilder>();
            source.AddSingleton(new EndPointsConfiguration(configure));
            source.TryAddSingleton(p =>
            {
                var builder = p.GetRequiredService<IProximityBuilder>();
                foreach (var configuration in p.GetServices<EndPointsConfiguration>())
                    configuration.Configure(p, builder);
                return builder.Build();
            });
            source.TryAddSingleton(p => p.GetRequiredService<IProximityEndPointProvider>().Get()); // the default one
            return source;
        }

        /// <summary>What one call to AddProximity adds.</summary>
        private sealed class EndPointsConfiguration
        {
            public EndPointsConfiguration(Action<IServiceProvider, IProximityBuilder> configure) => Configure = configure;
            public Action<IServiceProvider, IProximityBuilder> Configure { get; }
        }
    }
}
