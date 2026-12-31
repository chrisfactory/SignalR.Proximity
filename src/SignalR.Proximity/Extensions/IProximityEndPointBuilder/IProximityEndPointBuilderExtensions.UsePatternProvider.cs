using Microsoft.Extensions.DependencyInjection;
using SignalR.Proximity.Core;
using System;

namespace SignalR.Proximity
{
    public static partial class IProximityEndPointBuilderExtensions
    {
        /// <summary>
        /// Chooses the path of the hubs with a class of the application. The server must choose the same one.
        /// </summary>
        /// <typeparam name="TPatternProvider">The pattern provider type.</typeparam>
        /// <param name="builder">The builder.</param>
        /// <returns>The builder.</returns>
        public static IProximityEndPointBuilder UsePatternProvider<TPatternProvider>(this IProximityEndPointBuilder builder)
            where TPatternProvider : class, IPatternProvider
        {
            builder.Services.AddSingleton<IPatternProvider, TPatternProvider>();
            return builder;
        }
        /// <summary>
        /// Chooses the path of the hubs with a function. The server must choose the same one.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="actionPattern">Gives the path from the settings and the contract.</param>
        /// <returns>The builder.</returns>
        public static IProximityEndPointBuilder UsePatternProvider(this IProximityEndPointBuilder builder, Func<ProximityConfigurationCore, IContractDescriptor, string> actionPattern)
        {
            builder.Services.AddSingleton(actionPattern);
            builder.Services.AddSingleton<IPatternProvider, ActionPatternProvider>();
            return builder;
        }
    }
}
