using Microsoft.Extensions.DependencyInjection;
using System;

namespace SignalR.Proximity.Hosting
{
    public static partial class IProximityHubBuilderExtensions
    {
        /// <summary>
        /// Refuses, with a 403, the pages of any other origin. Without it, any page whose browser sends a valid cookie opens a WebSocket: CORS does not apply there.
        /// </summary>
        /// <remarks>
        /// List every origin that serves your pages, that of the hub included. Programs that are not browsers send no origin: they are accepted, and
        /// only an authorization stops them. It does not replace CORS, which a page from another origin still needs.
        /// </remarks>
        /// <param name="builder">The builder.</param>
        /// <param name="origins">Such as <c>https://app.example</c> or <c>http://localhost:5173</c>. Several calls add up.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException">There is no origin, or one of them is not an origin.</exception>
        public static IProximityHubBuilder AllowOrigins(this IProximityHubBuilder builder, params string[] origins)
        {
            ArgumentNullException.ThrowIfNull(origins);
            if (origins.Length == 0)
                throw new ArgumentException("AllowOrigins needs at least one origin.", nameof(origins));
            builder.Services.Configure<ProximityHubOptions>(o =>
            {
                o.Origins ??= new AllowedOrigins();
                foreach (var origin in origins)
                    o.Origins.Add(origin);
            });
            return builder;
        }

        /// <summary>
        /// Closes a connection when the authentication that opened it expires. Without it, a connection goes on receiving after the end of its session.
        /// </summary>
        /// <remarks>
        /// The client comes back by itself when the session has been renewed in the meantime, and is refused otherwise.
        /// It needs an authentication that tells when it expires, as cookies and JWT do. The date is strict: the tolerance of JwtBearer, five minutes, does not extend it.
        /// </remarks>
        /// <param name="builder">The builder.</param>
        /// <returns>The builder.</returns>
        public static IProximityHubBuilder CloseWhenSessionExpires(this IProximityHubBuilder builder)
        {
            builder.Services.Configure<ProximityHubOptions>(o => o.RefusesExpiredSessions = true);
            return builder.ConfigureHttpConnection(o => o.CloseOnAuthenticationExpiration = true);
        }
    }
}
