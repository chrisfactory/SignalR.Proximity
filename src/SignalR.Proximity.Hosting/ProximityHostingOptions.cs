namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// Settings shared by all the contracts of an application.
    /// </summary>
    public sealed class ProximityHostingOptions
    {
        /// <summary>
        /// How many connections a user may have at the same time, all contracts, sessions and devices together. No limit by default.
        /// </summary>
        /// <remarks>
        /// One more is refused with a 429, and those that are open stay. Each server counts its own.
        /// The local connections and those without a user are not counted.
        /// </remarks>
        public int? MaxConnectionsPerUser { get; set; }
    }
}
