using System;
using System.Text.Json.Serialization;

namespace SignalR.Proximity
{
    /// <summary>
    /// A connection of a client to a hub, as <see cref="IProximityMonitoring"/> describes it.
    /// </summary>
    /// <remarks>The hub writes it itself: its JSON form is fixed, whatever the JSON options of SignalR are.</remarks>
    [JsonConverter(typeof(ProximityConnectionInfoConverter))]
    public sealed class ProximityConnectionInfo
    {
        /// <summary>Gets the identifier of the connection.</summary>
        public string ConnectionId { get; init; } = "";

        /// <summary>Gets the identifier that SignalR gave to the user, null when the connection has none.</summary>
        public string? UserIdentifier { get; init; }

        /// <summary>Gets the name of the contract, as given by <see cref="ContractName.Of{TContract}"/>.</summary>
        public string Contract { get; init; } = "";

        /// <summary>Gets when the connection was opened, in UTC. A client that comes back has a new connection.</summary>
        public DateTimeOffset ConnectedAt { get; init; }

        /// <summary>Gets the groups joined with <c>JoinGroupsAsync</c>.</summary>
        public string[] Groups { get; init; } = Array.Empty<string>();

        /// <summary>Gets the transport: WebSockets, ServerSentEvents or LongPolling. Null when it is unknown.</summary>
        public string? Transport { get; init; }
    }
}
