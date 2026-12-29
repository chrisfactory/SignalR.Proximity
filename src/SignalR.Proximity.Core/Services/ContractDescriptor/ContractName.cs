namespace SignalR.Proximity
{
    /// <summary>
    /// Names a contract, for the methods that take contracts, such as <see cref="IProximityConnections.Disconnect(string[])"/>.
    /// </summary>
    public static class ContractName
    {
        /// <summary>
        /// Gets the name of a contract. It is the default path of its hub, and the <c>path</c> of its TypeScript object.
        /// </summary>
        /// <typeparam name="TContract">The type of the contract.</typeparam>
        /// <returns>The name.</returns>
        public static string Of<TContract>() => Of(typeof(TContract));

        internal static string Of(System.Type contract) => (contract.FullName ?? contract.Name).ToLowerInvariant();
    }
}
