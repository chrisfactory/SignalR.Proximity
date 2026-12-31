using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.Extensions.DependencyInjection;
using SignalR.Proximity.Core;
using System;

namespace SignalR.Proximity
{
    public static partial class IProximityEndPointBuilderExtensions
    {
        /// <summary>
        /// Configures the HTTP connection options, such as the access token. Called several times, the settings add up; those given to Connect come last.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="configureHttpConnection">Action to configure options.</param>
        /// <returns>The builder.</returns>
        public static IProximityEndPointBuilder ConfigureHttpConnection(this IProximityEndPointBuilder builder, Action<HttpConnectionOptions> configureHttpConnection)
        {
            builder.Services.AddSingleton(configureHttpConnection);
            return builder;
        }

    }
}
