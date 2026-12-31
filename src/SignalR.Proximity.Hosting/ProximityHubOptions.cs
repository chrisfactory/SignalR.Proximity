using Microsoft.AspNetCore.SignalR;
using System;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// What clients may do on a mapped contract. Carried by the endpoint, so that the same hub can be mapped with different rules.
    /// </summary>
    internal sealed class ProximityHubOptions
    {
        public static readonly ProximityHubOptions Default = new ProximityHubOptions();

        public static readonly ProximityHubOptions Closed = new ProximityHubOptions
        {
            NotifyPolicy = _ => false,
            GroupPolicy = _ => new ValueTask<bool>(false),
        };

        /// <summary>Tells who may notify. Null when every client may.</summary>
        public Func<HubCallerContext, bool>? NotifyPolicy { get; set; }

        public Func<ProximityGroupRequest, ValueTask<bool>>? GroupPolicy { get; set; }

        /// <summary>The origins whose pages may connect. Null when every origin may.</summary>
        public AllowedOrigins? Origins { get; set; }

        /// <summary>Goes with the closing of the connections whose session expires: they do not come back with it.</summary>
        public bool RefusesExpiredSessions { get; set; }

        /// <summary>The contract, for those that count its connections.</summary>
        public string Contract { get; set; } = "";

        public int? MaxContractConnectionsPerUser { get; set; }

        /// <summary>All contracts together.</summary>
        public int? MaxConnectionsPerUser { get; set; }

        public bool LimitsConnections => MaxConnectionsPerUser != null || MaxContractConnectionsPerUser != null;

        public bool NeedsGuard => Origins != null || RefusesExpiredSessions || LimitsConnections;
    }
}
