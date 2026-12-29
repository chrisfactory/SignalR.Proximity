namespace SignalR.Proximity
{
    /// <summary>
    /// A contract like the others, about the connections themselves. Its hub, mapped with <c>MapProximityConnections</c>, does what it is asked instead of passing it on:
    /// <c>cnx.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.Disconnect())</c>.
    /// </summary>
    /// <remarks>
    /// The target is made of users, of groups, or of everyone. The connections to this hub, and the local ones of its program, are never cut.
    /// A participant that attaches an object to follow what happens only has to write <see cref="Disconnected"/>.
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
        /// Tells every participant that connections have been cut, whoever asked for it.
        /// </summary>
        /// <param name="users">The users who had these connections. Those without a name are not in it.</param>
        /// <param name="connections">The number of connections.</param>
        void Disconnected(string[] users, int connections) { }
    }
}
