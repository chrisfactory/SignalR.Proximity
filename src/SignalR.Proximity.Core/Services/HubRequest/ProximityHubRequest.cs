using System.Collections.Generic;
using System.Text.Json.Serialization;
namespace SignalR.Proximity
{
    /// <summary>
    /// What a client asks the hub.
    /// </summary>
    public class ProximityHubRequest
    {
        /// <summary>
        /// The method of the contract to call. Null when the request is about the groups of the client.
        /// </summary>
        [JsonPropertyName("Argument")]
        public string? Argument { get; set; }

        /// <summary>
        /// Not used: the arguments of the method travel beside the request.
        /// </summary>
        [JsonPropertyName("Arguments")]
        public IReadOnlyList<string>? Arguments { get; set; }

        /// <summary>
        /// Whom to call, or which groups to join or quit.
        /// </summary>
        [JsonPropertyName("Scope")]
        public ScopeDefinitionBase? Scope { get; set; }
    }
}
