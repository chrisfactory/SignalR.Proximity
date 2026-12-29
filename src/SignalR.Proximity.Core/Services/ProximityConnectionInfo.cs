using System;
using System.Text.Json.Serialization;

namespace SignalR.Proximity
{
    /// <summary>
    /// A connection of a client to a hub, as <see cref="IProximityConnections"/> describes it.
    /// </summary>
    /// <remarks>The hub writes it itself: the names are fixed here, whatever the JSON options of SignalR are.</remarks>
    public sealed class ProximityConnectionInfo
    {
        /// <summary>Gets the identifier of the connection.</summary>
        [JsonPropertyName("connectionId")]
        public string ConnectionId { get; init; } = "";

        /// <summary>Gets the name of the user, null when the connection has none.</summary>
        [JsonPropertyName("user")]
        public string? User { get; init; }

        /// <summary>Gets the name of the contract, as given by <see cref="ContractName.Of{TContract}"/>.</summary>
        [JsonPropertyName("contract")]
        public string Contract { get; init; } = "";

        /// <summary>Gets when the connection was opened, in UTC. A client that comes back has a new connection.</summary>
        [JsonPropertyName("connectedAt")]
        public DateTimeOffset ConnectedAt { get; init; }

        /// <summary>Gets the groups joined with <c>JoinGroupsAsync</c>.</summary>
        [JsonPropertyName("groups")]
        public string[] Groups { get; init; } = Array.Empty<string>();

        /// <summary>Gets the transport: WebSockets, ServerSentEvents or LongPolling. Null when it is unknown.</summary>
        [JsonPropertyName("transport")]
        public string? Transport { get; init; }
    }
}
