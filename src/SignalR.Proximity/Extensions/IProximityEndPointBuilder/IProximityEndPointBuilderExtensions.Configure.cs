using Microsoft.Extensions.DependencyInjection;
using System;
namespace SignalR.Proximity
{
    /// <summary>
    /// The settings of an end point, for <see cref="IProximityEndPointBuilder"/>.
    /// </summary>
    public static partial class IProximityEndPointBuilderExtensions
    {
        /// <summary>
        /// Adds a prefix to the path of the hubs, such as <c>/realtime</c>. On the server, the same one is read from the configuration given to MapProximity.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="patternBase">The prefix.</param>
        /// <returns>The builder.</returns>
        public static IProximityEndPointBuilder UsePatternBase(this IProximityEndPointBuilder builder, string patternBase)
        {
            builder.Services.Configure<ProximityEndPointConfig>(c => c.PatternBase = patternBase);

            return builder;
        }

        /// <summary>
        /// Adds a suffix to the path of the hubs, after a dot. On the server, the same one is read from the configuration given to MapProximity.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="patternPostfix">The suffix.</param>
        /// <returns>The builder.</returns>
        public static IProximityEndPointBuilder UsePatternPostfix(this IProximityEndPointBuilder builder, string patternPostfix)
        {
            builder.Services.Configure<ProximityEndPointConfig>(c => c.PatternPostfix = patternPostfix);

            return builder;
        }

        /// <summary>
        /// Adds the name of the machine to the path of the hubs, after a dot. The hub and its clients then only meet when they run on the same machine: each developer has their own.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="patternMachineNamePostfix">True to add it.</param>
        /// <returns>The builder.</returns>
        public static IProximityEndPointBuilder UsePatternMachineNamePostfix(this IProximityEndPointBuilder builder, bool patternMachineNamePostfix)
        {
            builder.Services.Configure<ProximityEndPointConfig>(c => c.PatternMachineNamePostfix = patternMachineNamePostfix);

            return builder;
        }

    }
}
