using System.Collections.Generic;
using System.Text.Json.Serialization;
namespace SignalR.Proximity
{
    /// <summary>
    /// Represents a notification message.
    /// </summary>
    public class ProximityHubRequest
    {
        /// <summary>
        /// The notification argument. 
        /// </summary>
        [JsonPropertyName("Argument")]
        public string? Argument { get; set; }

        /// <summary>
        /// The notification arguments. 
        /// </summary>
        [JsonPropertyName("Arguments")]
        public IReadOnlyList<string>? Arguments { get; set; }

        /// <summary>
        /// The scope of notification.
        /// </summary>
        [JsonPropertyName("Scope")]
        public ScopeDefinitionBase? Scope { get; set; }
    }
}
