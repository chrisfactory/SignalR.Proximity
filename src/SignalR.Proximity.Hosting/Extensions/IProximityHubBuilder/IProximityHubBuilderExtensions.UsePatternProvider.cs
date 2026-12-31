using Microsoft.Extensions.DependencyInjection;
using SignalR.Proximity.Core;
using System;

namespace SignalR.Proximity.Hosting
{
    public static partial class IProximityHubBuilderExtensions
    {
        /// <summary>
        /// Chooses the path of the hub with a class of the application. The clients must choose the same one.
        /// </summary>
        /// <typeparam name="TPatternProvider">The pattern provider type.</typeparam>
        /// <param name="builder">The builder.</param>
        /// <returns>The builder.</returns>
        public static IProximityHubBuilder UsePatternProvider<TPatternProvider>(this IProximityHubBuilder builder)
            where TPatternProvider : class, IPatternProvider
        {
            builder.Services.AddSingleton<IPatternProvider, TPatternProvider>();
            return builder;
        }
        /// <summary>
        /// Chooses the path of the hub with a function. The clients must choose the same one.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="actionPattern">Gives the path from the settings and the contract.</param>
        /// <returns>The builder.</returns>
        public static IProximityHubBuilder UsePatternProvider(this IProximityHubBuilder builder, Func<ProximityConfigurationCore, IContractDescriptor, string> actionPattern)
        {
            builder.Services.AddSingleton(actionPattern);
            builder.Services.AddSingleton<IPatternProvider, ActionPatternProvider>();
            return builder;
        }

    }
}
