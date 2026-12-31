using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
namespace SignalR.Proximity
{
    /// <summary>
    /// Whom a request is about, or which groups it joins or quits. It is what travels to the hub.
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
        /// <param name="request">What is asked, such as <c>Notify.Group</c>.</param>
        /// <param name="arguments">Its names, when it takes several.</param>
        /// <param name="argument">Its name, when it takes one.</param>
        protected ScopeDefinitionBase(string request, IReadOnlyList<string>? arguments, string? argument)
        {
            Request = request;
            Arguments = arguments?.ToArray(); // a copy: the caller may reuse its array before the message leaves
            Argument = argument;
        }

        /// <summary>
        /// What is asked, such as <c>Notify.Group</c>.
        /// </summary>
        [JsonPropertyName("Request")]
        public string? Request { get; set; }

        /// <summary>
        /// The names of the users, groups or connections, when it takes several.
        /// </summary>
        [JsonPropertyName("Arguments")]
        public IReadOnlyList<string>? Arguments { get; set; }

        /// <summary>
        /// The name of the user, group or connection, when it takes one.
        /// </summary>
        [JsonPropertyName("Argument")]
        public string? Argument { get; set; }
    }
}
