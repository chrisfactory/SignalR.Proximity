using Microsoft.Extensions.DependencyInjection;
using SignalR.Proximity.Hosting;
using System;

namespace SignalR.Proximity
{
    /// <summary>
    /// Adds the end point of the hubs mapped in this very program.
    /// </summary>
    public static class LocalEndPointExtensions
    {
        /// <summary>
        /// Adds the hubs of this program as the default end point. Connections are used exactly as those of a remote end point,
        /// but nothing goes through the network, and they are trusted: ReceiveOnly and UseGroupPolicy do not restrict them.
        /// </summary>
        /// <param name="source">The builder.</param>
        /// <param name="configure">The configuration of the end point.</param>
        /// <returns>The builder.</returns>
        public static IProximityBuilder AddLocalEndPoint(this IProximityBuilder source, Action<IProximityEndPointBuilder>? configure = null) =>
            source.AddEndPoint(b => Configure(source, b, configure));

        /// <summary>
        /// Adds the hubs of this program as a named end point.
        /// </summary>
        /// <param name="source">The builder.</param>
        /// <param name="name">The name of the end point.</param>
        /// <param name="configure">The configuration of the end point.</param>
        /// <returns>The builder.</returns>
        public static IProximityBuilder AddLocalEndPoint(this IProximityBuilder source, string name, Action<IProximityEndPointBuilder>? configure = null) =>
            source.AddEndPoint(name, b => Configure(source, b, configure));

        private static void Configure(IProximityBuilder source, IProximityEndPointBuilder endPoint, Action<IProximityEndPointBuilder>? configure)
        {
            var application = (source as ProximityBuilder)?.ApplicationServices
                ?? throw new InvalidOperationException("AddLocalEndPoint needs the builder given by AddProximity.");
            endPoint.Services.AddSingleton<IConnectionTransport>(new LocalTransport(application));
            configure?.Invoke(endPoint);
        }
    }
}
