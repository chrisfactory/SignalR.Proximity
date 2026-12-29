using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    public static partial class IProximityHubBuilderExtensions
    {
        /// <summary>
        /// Makes the contract receive-only: a client that notifies gets an error. Without it, clients notify each other freely.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="except">
        /// Recognizes the connections that may notify all the same, such as an application server, from their authenticated identity.
        /// Never rely on something the client merely declares.
        /// </param>
        /// <returns>The builder.</returns>
        public static IProximityHubBuilder ReceiveOnly(this IProximityHubBuilder builder, Func<HubCallerContext, bool>? except = null)
        {
            builder.Services.Configure<ProximityHubOptions>(o => o.NotifyPolicy = except ?? (_ => false));
            return builder;
        }

        /// <summary>
        /// Decides which groups a client may join. Without it, a client joins any group whose name it knows.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="policy">Returns true to accept the client in the group.</param>
        /// <returns>The builder.</returns>
        public static IProximityHubBuilder UseGroupPolicy(this IProximityHubBuilder builder, Func<ProximityGroupRequest, ValueTask<bool>> policy)
        {
            ArgumentNullException.ThrowIfNull(policy);
            builder.Services.Configure<ProximityHubOptions>(o => o.GroupPolicy = policy);
            return builder;
        }

        /// <summary>
        /// Decides which groups a client may join. Without it, a client joins any group whose name it knows.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="policy">Returns true to accept the client in the group.</param>
        /// <returns>The builder.</returns>
        public static IProximityHubBuilder UseGroupPolicy(this IProximityHubBuilder builder, Func<ProximityGroupRequest, bool> policy)
        {
            ArgumentNullException.ThrowIfNull(policy);
            return builder.UseGroupPolicy(request => ValueTask.FromResult(policy(request)));
        }

        /// <summary>
        /// Tells the session of each connection, for <see cref="IProximityManagement.DisconnectSession"/>. For <c>MapProximityManagement</c>, once for all the contracts.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="session">
        /// Reads the session in the authenticated identity of the connection, such as a claim that the application writes at each sign-in. Null when it has none.
        /// Never rely on something the client merely declares.
        /// </param>
        /// <returns>The builder.</returns>
        public static IProximityHubBuilder UseSession(this IProximityHubBuilder builder, Func<HubCallerContext, string?> session)
        {
            ArgumentNullException.ThrowIfNull(session);
            builder.Services.Configure<ProximityHubOptions>(o => o.Session = session);
            return builder;
        }
    }
}
