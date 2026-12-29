namespace SignalR.Proximity
{
    /// <summary>
    /// A contract like the others, to see the connections of the clients. Its hub is mapped with <c>MapProximityMonitoring</c>.
    /// </summary>
    /// <remarks>
    /// The connections to this contract and to <see cref="IProximityManagement"/>, and the local ones of the program of the hub, are not shown.
    /// A participant only has to write the methods that interest it.
    /// </remarks>
    public interface IProximityMonitoring
    {
        /// <summary>
        /// Asks the hub which connections the target has, on every contract: <c>cnx.Notifier.ToAll().NotifyAndWaitAsync(m => m.List())</c>.
        /// The answer is <see cref="Listed"/>.
        /// </summary>
        void List() { }

        /// <summary>
        /// Asks the hub which connections the target has, on these contracts only. The answer is <see cref="Listed"/>.
        /// </summary>
        /// <param name="contracts">The names given by <see cref="ContractName.Of{TContract}"/>.</param>
        void List(params string[] contracts) { }

        /// <summary>
        /// Answers <see cref="List()"/>, only to the participant that asked. What <see cref="Connected"/> and <see cref="Disconnected"/> tell afterwards completes it.
        /// </summary>
        /// <param name="connections">The open connections, the oldest first.</param>
        void Listed(ProximityConnectionInfo[] connections) { }

        /// <summary>
        /// Tells every participant that a client has connected.
        /// </summary>
        /// <param name="connection">The connection. It has joined no group yet.</param>
        void Connected(ProximityConnectionInfo connection) { }

        /// <summary>
        /// Tells every participant that a connection has ended.
        /// </summary>
        /// <param name="connection">The connection, as it was.</param>
        /// <param name="requested">Whether it was cut through <see cref="IProximityManagement"/>.</param>
        void Disconnected(ProximityConnectionInfo connection, bool requested) { }
    }
}
