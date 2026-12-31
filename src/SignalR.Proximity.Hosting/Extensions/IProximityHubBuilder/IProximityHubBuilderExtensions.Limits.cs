using Microsoft.Extensions.DependencyInjection;
using System;

namespace SignalR.Proximity.Hosting
{
    public static partial class IProximityHubBuilderExtensions
    {
        /// <summary>
        /// Limits how many connections to this contract a user may have at the same time, all sessions and devices together.
        /// </summary>
        /// <remarks>
        /// One more is refused with a 429, and those that are open stay. It adds to <see cref="ProximityHostingOptions.MaxConnectionsPerUser"/>: the first limit
        /// that is reached refuses. Each server counts its own. The local connections and those without a user are not counted.
        /// </remarks>
        /// <param name="builder">The builder.</param>
        /// <param name="max">At least 1.</param>
        /// <returns>The builder.</returns>
        public static IProximityHubBuilder LimitConnectionsPerUser(this IProximityHubBuilder builder, int max)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
            builder.Services.Configure<ProximityHubOptions>(o => o.MaxContractConnectionsPerUser = max);
            return builder;
        }
    }
}
