using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SignalR.Proximity.Core;
using SignalR.Proximity;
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
        /// Maps a Proximity hub, with a path read from a configuration section.
        /// </summary>
        /// <typeparam name="TContract">The contract type.</typeparam>
        /// <param name="builder">The route builder.</param>
        /// <param name="config">The configuration section. Its names are PatternBase, PatternPostfix and PatternMachineNamePostfix.</param>
        /// <returns>The endpoint, to add conventions such as RequireAuthorization.</returns>
        public static HubEndpointConventionBuilder MapProximity<TContract>(this IEndpointRouteBuilder builder, IConfiguration config)
        {
            return builder.InnerMapProximity<ProximityHub<TContract>, TContract>(config, null);
        }
        /// <summary>
        /// Maps a Proximity hub, with settings.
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
        /// Maps a Proximity hub, with a path read from a configuration section, and settings.
        /// </summary>
        /// <typeparam name="TContract">The contract type.</typeparam>
        /// <param name="builder">The route builder.</param>
        /// <param name="config">The configuration section. Its names are PatternBase, PatternPostfix and PatternMachineNamePostfix.</param>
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
        /// Maps a custom Proximity hub, with a path read from a configuration section.
        /// </summary>
        /// <typeparam name="TProximityHub">The hub type.</typeparam>
        /// <typeparam name="TContract">The contract type.</typeparam>
        /// <param name="builder">The route builder.</param>
        /// <param name="config">The configuration section. Its names are PatternBase, PatternPostfix and PatternMachineNamePostfix.</param>
        /// <returns>The endpoint, to add conventions such as RequireAuthorization.</returns>
        public static HubEndpointConventionBuilder MapProximity<TProximityHub, TContract>(this IEndpointRouteBuilder builder, IConfiguration config)
          where TProximityHub : ProximityHub<TContract>
        {
            return builder.InnerMapProximity<TProximityHub, TContract>(config, null);
        }
        /// <summary>
        /// Maps a custom Proximity hub, with settings.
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
        /// Maps a custom Proximity hub, with a path read from a configuration section, and settings.
        /// </summary>
        /// <typeparam name="TProximityHub">The hub type.</typeparam>
        /// <typeparam name="TContract">The contract type.</typeparam>
        /// <param name="builder">The route builder.</param>
        /// <param name="config">The configuration section. Its names are PatternBase, PatternPostfix and PatternMachineNamePostfix.</param>
        /// <param name="configureOptions">The configuration action.</param>
        /// <returns>The endpoint, to add conventions such as RequireAuthorization.</returns>
        public static HubEndpointConventionBuilder MapProximity<TProximityHub, TContract>(this IEndpointRouteBuilder builder, IConfiguration config, Action<IProximityHubBuilder> configureOptions)
             where TProximityHub : ProximityHub<TContract>
        {
            return builder.InnerMapProximity<TProximityHub, TContract>(config, configureOptions);
        }
        /// <summary>
        /// Maps the hub of <see cref="IProximityMonitoring"/>, which shows the connections of the clients to the other hubs of this program.
        /// </summary>
        /// <remarks>
        /// Whoever is accepted sees who is connected: give it an authorization of ASP.NET Core,
        /// as in <c>MapProximityMonitoring().RequireAuthorization("policy")</c>. Without one, only the local connections of this program are accepted.
        /// When people sign in with a cookie, add <c>AllowOrigins</c> too, or a page from another origin acts with the rights of its visitor.
        /// A connection to this hub is closed when its authentication expires.
        /// </remarks>
        /// <param name="builder">The endpoint route builder.</param>
        /// <param name="configureOptions">The options to configure the hub.</param>
        /// <returns>The endpoint of the hub.</returns>
        public static HubEndpointConventionBuilder MapProximityMonitoring(this IEndpointRouteBuilder builder, Action<IProximityHubBuilder>? configureOptions = null) =>
            builder.InnerMapProximity<MonitoringHub, IProximityMonitoring>(null, ClosedWithItsSession + configureOptions);

        /// <summary>
        /// Maps the hub of <see cref="IProximityManagement"/>, which cuts the connections of users, of groups, of clients or of everyone to the other hubs of this program.
        /// </summary>
        /// <remarks>
        /// Whoever is accepted can disconnect anybody: give it an authorization of ASP.NET Core,
        /// as in <c>MapProximityManagement().RequireAuthorization("policy")</c>. Without one, only the local connections of this program are accepted.
        /// When people sign in with a cookie, add <c>AllowOrigins</c> too, or a page from another origin acts with the rights of its visitor.
        /// A connection to this hub is closed when its authentication expires.
        /// </remarks>
        /// <param name="builder">The endpoint route builder.</param>
        /// <param name="readSession">
        /// Reads the session of a connection, on any contract, for <see cref="IProximityManagement.DisconnectSession"/>: such as a claim that the application writes
        /// at each sign-in. Null when it has none. Never rely on something the client merely declares.
        /// </param>
        /// <param name="configureOptions">The options to configure the hub.</param>
        /// <returns>The endpoint of the hub.</returns>
        public static HubEndpointConventionBuilder MapProximityManagement(this IEndpointRouteBuilder builder, Func<HubCallerContext, string?>? readSession = null, Action<IProximityHubBuilder>? configureOptions = null) =>
            builder.InnerMapProximity<ManagementHub, IProximityManagement>(null, ClosedWithItsSession + (p => p.Services.Configure<ProximityHubOptions>(o => o.Session = readSession)) + configureOptions);

        private static readonly Action<IProximityHubBuilder> ClosedWithItsSession = p => p.CloseWhenSessionExpires();

        private static HubEndpointConventionBuilder InnerMapProximity<TProximityHub, TContract>(this IEndpointRouteBuilder builder, IConfiguration? config, Action<IProximityHubBuilder>? configureOptions)
        where TProximityHub : ProximityHub<TContract>
        {
            if ((typeof(TContract) == typeof(IProximityMonitoring) || typeof(TContract) == typeof(IProximityManagement)) && !typeof(IAboutConnectionsHub).IsAssignableFrom(typeof(TProximityHub)))
                throw new InvalidOperationException($"{typeof(TContract).Name} has its own hub: call Map{typeof(TContract).Name.Substring(1)}().");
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
