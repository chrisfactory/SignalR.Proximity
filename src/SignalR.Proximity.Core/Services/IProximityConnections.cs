namespace SignalR.Proximity
{
    /// <summary>
    /// A contract like the others, about the connections themselves. Its hub, mapped with <c>MapProximityConnections</c>, does what it is asked instead of passing it on:
    /// <c>cnx.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.Disconnect())</c>.
    /// </summary>
    /// <remarks>
    /// The target is made of users, of groups, or of everyone. The connections to this hub, and the local ones of its program, are never cut.
    /// A participant that attaches an object to follow what happens only has to write the methods that interest it.
    /// </remarks>
    public interface IProximityConnections
    {
        /// <summary>
        /// Asks the hub to cut the connections of the target, on every contract. The clients come back by themselves, if the hub still accepts them.
        /// </summary>
        void Disconnect() { }

        /// <summary>
        /// Asks the hub to cut the connections of the target, on these contracts only.
        /// </summary>
        /// <param name="contracts">The names given by <see cref="ContractName.Of{TContract}"/>.</param>
        void Disconnect(params string[] contracts) { }

        /// <summary>
        /// Asks the hub which connections the target has, on every contract. The answer is <see cref="Listed"/>.
        /// </summary>
        void List() { }

        /// <summary>
        /// Asks the hub which connections the target has, on these contracts only. The answer is <see cref="Listed"/>.
        /// </summary>
        /// <param name="contracts">The names given by <see cref="ContractName.Of{TContract}"/>.</param>
        void List(params string[] contracts) { }

        /// <summary>
        /// Answers <see cref="List()"/>, only to the participant that asked.
        /// </summary>
        /// <param name="connections">The open connections, the oldest first.</param>
        void Listed(ProximityConnectionInfo[] connections) { }

        /// <summary>
        /// Tells every participant that connections have been cut, whoever asked for it.
        /// </summary>
        /// <param name="connections">The connections, as they were.</param>
        void Disconnected(ProximityConnectionInfo[] connections) { }
    }
}
