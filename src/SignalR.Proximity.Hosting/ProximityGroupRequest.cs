using Microsoft.AspNetCore.SignalR;
using System.Security.Claims;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// A client asking to join a group.
    /// </summary>
    public sealed class ProximityGroupRequest
    {
        internal ProximityGroupRequest(string group, HubCallerContext connection)
        {
            Group = group;
            Connection = connection;
        }

        /// <summary>
        /// Gets the name of the group the client wants to join.
        /// </summary>
        public string Group { get; }

        /// <summary>
        /// Gets the connection of the client.
        /// </summary>
        public HubCallerContext Connection { get; }

        /// <summary>
        /// Gets the authenticated user, if any.
        /// </summary>
        public ClaimsPrincipal? User => Connection.User;

        /// <summary>
        /// Gets the identifier that SignalR gave to the user, if any.
        /// </summary>
        public string? UserIdentifier => Connection.UserIdentifier;
    }
}
