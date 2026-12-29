namespace SignalR.Proximity
{
    /// <summary>
    /// A contract like the others, to act on the connections. Its hub, mapped with <c>MapProximityManagement</c>, does what it is asked instead of passing it on:
    /// <c>cnx.Notifier.ToUsers("ada").NotifyAndWaitAsync(c => c.Disconnect())</c>. It sends nothing back.
    /// </summary>
    /// <remarks>
    /// The target is made of users, of groups, of clients designated by the identifier of their connection, or of everyone.
    /// The connections to this contract and to <see cref="IProximityMonitoring"/>, and the local ones of the program of the hub, are never cut.
    /// </remarks>
    public interface IProximityManagement
    {
        /// <summary>
        /// Cuts the connections of the target, on every contract. The clients come back by themselves, if the hub still accepts them.
        /// </summary>
        void Disconnect();

        /// <summary>
        /// Cuts the connections of the target, on these contracts only.
        /// </summary>
        /// <param name="contracts">The names given by <see cref="ContractName.Of{TContract}"/>.</param>
        void Disconnect(params string[] contracts);

        /// <summary>
        /// Cuts the connections that the target has in this session, on every contract: the other devices of the user stay connected.
        /// The hub has to know the session of a connection: <c>MapProximityManagement(p => p.UseSession(...))</c>.
        /// </summary>
        /// <param name="session">The session, as <c>UseSession</c> gives it.</param>
        void DisconnectSession(string session);
    }
}
