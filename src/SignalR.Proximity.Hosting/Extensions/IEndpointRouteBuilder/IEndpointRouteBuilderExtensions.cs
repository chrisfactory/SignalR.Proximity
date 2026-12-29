using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SignalR.Proximity.Core;
using SignalR.Proximity.Hosting;
using System;

namespace Microsoft.AspNetCore.Builder
{
    /// <summary>
    /// Extensions for <see cref="IEndpointRouteBuilder"/>.
    /// </summary>
    public static partial class IEndpointRouteBuilderExtensions
    {
        /// <summary>
        /// Maps a Proximity hub.
        /// </summary>
        /// <typeparam name="TContract">The contract type.</typeparam>
        /// <param name="builder">The route builder.</param>
        /// <returns>The endpoint, to add conventions such as RequireAuthorization.</returns>
        public static HubEndpointConventionBuilder MapProximity<TContract>(this IEndpointRouteBuilder builder)
        {
            return builder.InnerMapProximity<ProximityHub<TContract>, TContract>(null, null);
        }
        /// <summary>
        /// Maps a Proximity hub with a pattern.
        /// </summary>
        /// <typeparam name="TContract">The contract type.</typeparam>
        /// <param name="builder">The route builder.</param>
        /// <param name="config">The configuration.</param>
        /// <returns>The endpoint, to add conventions such as RequireAuthorization.</returns>
        public static HubEndpointConventionBuilder MapProximity<TContract>(this IEndpointRouteBuilder builder, IConfiguration config)
        {
            return builder.InnerMapProximity<ProximityHub<TContract>, TContract>(config, null);
        }
        /// <summary>
        /// Maps a Proximity hub with configuration.
        /// </summary>
        /// <typeparam name="TContract">The contract type.</typeparam>
        /// <param name="builder">The route builder.</param>
        /// <param name="configureOptions">The configuration action.</param>
        /// <returns>The endpoint, to add conventions such as RequireAuthorization.</returns>
        public static HubEndpointConventionBuilder MapProximity<TContract>(this IEndpointRouteBuilder builder, Action<IProximityHubBuilder>? configureOptions)
        {
            return builder.InnerMapProximity<ProximityHub<TContract>, TContract>(null, configureOptions);
        }
        /// <summary>
        /// Maps a Proximity hub with pattern and configuration.
        /// </summary>
        /// <typeparam name="TContract">The contract type.</typeparam>
        /// <param name="builder">The route builder.</param>
        /// <param name="config">The configuration.</param>
        /// <param name="configureOptions">The configuration action.</param>
        /// <returns>The endpoint, to add conventions such as RequireAuthorization.</returns>
        public static HubEndpointConventionBuilder MapProximity<TContract>(this IEndpointRouteBuilder builder, IConfiguration config, Action<IProximityHubBuilder> configureOptions)
        {
            return builder.InnerMapProximity<ProximityHub<TContract>, TContract>(config, configureOptions);
        }


        /// <summary>
        /// Maps a custom Proximity hub.
        /// </summary>
        /// <typeparam name="TProximityHub">The hub type.</typeparam>
        /// <typeparam name="TContract">The contract type.</typeparam>
        /// <param name="builder">The route builder.</param>
        /// <returns>The endpoint, to add conventions such as RequireAuthorization.</returns>
        public static HubEndpointConventionBuilder MapProximity<TProximityHub, TContract>(this IEndpointRouteBuilder builder)
         where TProximityHub : ProximityHub<TContract>
        {
            return builder.InnerMapProximity<TProximityHub, TContract>(null, null);
        }
        /// <summary>
        /// Maps a custom Proximity hub with a pattern.
        /// </summary>
        /// <typeparam name="TProximityHub">The hub type.</typeparam>
        /// <typeparam name="TContract">The contract type.</typeparam>
        /// <param name="builder">The route builder.</param>
        /// <param name="config">The configuration.</param>
        /// <returns>The endpoint, to add conventions such as RequireAuthorization.</returns>
        public static HubEndpointConventionBuilder MapProximity<TProximityHub, TContract>(this IEndpointRouteBuilder builder, IConfiguration config)
          where TProximityHub : ProximityHub<TContract>
        {
            return builder.InnerMapProximity<TProximityHub, TContract>(config, null);
        }
        /// <summary>
        /// Maps a custom Proximity hub with configuration.
        /// </summary>
        /// <typeparam name="TProximityHub">The hub type.</typeparam>
        /// <typeparam name="TContract">The contract type.</typeparam>
        /// <param name="builder">The route builder.</param>
        /// <param name="configureOptions">The configuration action.</param>
        /// <returns>The endpoint, to add conventions such as RequireAuthorization.</returns>
        public static HubEndpointConventionBuilder MapProximity<TProximityHub, TContract>(this IEndpointRouteBuilder builder, Action<IProximityHubBuilder> configureOptions)
            where TProximityHub : ProximityHub<TContract>
        {
            return builder.InnerMapProximity<TProximityHub, TContract>(null, configureOptions);
        }
        /// <summary>
        /// Maps a custom Proximity hub with pattern and configuration.
        /// </summary>
        /// <typeparam name="TProximityHub">The hub type.</typeparam>
        /// <typeparam name="TContract">The contract type.</typeparam>
        /// <param name="builder">The route builder.</param>
        /// <param name="config">The configuration.</param>
        /// <param name="configureOptions">The configuration action.</param>
        /// <returns>The endpoint, to add conventions such as RequireAuthorization.</returns>
        public static HubEndpointConventionBuilder MapProximity<TProximityHub, TContract>(this IEndpointRouteBuilder builder, IConfiguration config, Action<IProximityHubBuilder> configureOptions)
             where TProximityHub : ProximityHub<TContract>
        {
            return builder.InnerMapProximity<TProximityHub, TContract>(config, configureOptions);
        }
        private static HubEndpointConventionBuilder InnerMapProximity<TProximityHub, TContract>(this IEndpointRouteBuilder builder, IConfiguration? config, Action<IProximityHubBuilder>? configureOptions)
        where TProximityHub : ProximityHub<TContract>
        {
            var proximityBuilder = builder.ServiceProvider.GetService<IProximityHubBuilder<TProximityHub, TContract>>()
                ?? throw new InvalidOperationException($"MapProximity<{typeof(TContract).Name}>() needs the services of the hub: add services.AddProximity(), without argument, from SignalR.Proximity.Hosting. The one that takes a function only adds an end point.");
            proximityBuilder.UseEndpointRouteBuilder(builder);
            if (config != null) 
                proximityBuilder.Services.Configure<ProximityConfigurationCore>(config); 
            else 
                proximityBuilder.Services.Configure<ProximityConfigurationCore>(options => { });

            configureOptions?.Invoke(proximityBuilder);
            return proximityBuilder.Build();
        }
    }
}
