using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
namespace SignalR.Proximity
{
    /// <summary>
    /// Represents a base type to define a SignalR notification scope.
    /// </summary>
    public class ScopeDefinitionBase
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ScopeDefinitionBase"/> class.
        /// </summary>
        public ScopeDefinitionBase() { }

        /// <summary>
        /// Initializes a new instance of the <see cref="ScopeDefinitionBase"/>.
        /// </summary>
        /// <param name="request" cref="Request"/>
        /// <param name="arguments" cref="Arguments"/>
        /// <param name="argument" cref="Argument"/>
        protected ScopeDefinitionBase(string request, IReadOnlyList<string>? arguments, string? argument)
        {
            Request = request;
            Arguments = arguments?.ToArray(); // a copy: the caller may reuse its array before the message leaves
            Argument = argument;
        }

        /// <summary>
        /// Represents the target query.
        /// </summary>
        [JsonPropertyName("Request")]
        public string? Request { get; set; }

        /// <summary>
        /// Represents the query arguments.
        /// </summary>
        [JsonPropertyName("Arguments")]
        public IReadOnlyList<string>? Arguments { get; set; }

        /// <summary>
        /// Represents the query argument.
        /// </summary>
        [JsonPropertyName("Argument")]
        public string? Argument { get; set; }
    }
}
