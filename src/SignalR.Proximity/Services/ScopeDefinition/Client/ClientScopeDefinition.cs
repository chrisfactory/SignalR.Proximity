using System.Collections.Generic;

namespace SignalR.Proximity
{
    /// <summary>
    ///  A request of a client about its own groups. <see cref="IClient{TContract}"/> sends it.
    /// </summary>
    public class ClientScopeDefinition : ScopeDefinitionBase
    {
        internal const string ClientJoinGroups = "Client.Join.Groups";
        internal const string ClientQuitGroups = "Client.Quit.Groups";

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientScopeDefinition"/> class.
        /// </summary>
        public ClientScopeDefinition() : base() { }

        private ClientScopeDefinition(string request, IReadOnlyList<string> arguments) : base(request, arguments, null) { }

        /// <summary>
        ///     Asks to join groups.
        /// </summary>
        /// <param name="groups">
        ///    The groups names.
        /// </param>
        /// <returns>
        ///     Instance of the <see cref="ClientScopeDefinition"/> class represents a request to join groups.
        /// </returns>
        public static ClientScopeDefinition JoinGroups(string[] groups) => new ClientScopeDefinition(ClientJoinGroups, groups);

        /// <summary>
        ///     Asks to quit groups.
        /// </summary>
        /// <param name="groups">
        ///    The groups names.
        /// </param>
        /// <returns>
        ///     Instance of the <see cref="ClientScopeDefinition"/> class represents a request to quit groups.
        /// </returns>
        public static ClientScopeDefinition QuitGroups(string[] groups) => new ClientScopeDefinition(ClientQuitGroups, groups);

    }
}
