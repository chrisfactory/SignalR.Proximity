namespace SignalR.Proximity
{
    /// <summary>
    /// The end points added with AddProximity.
    /// </summary>
    public interface IProximityEndPointProvider
    {
        /// <summary>
        /// Gets the end point added without a name.
        /// </summary>
        /// <returns>The end point.</returns>
        /// <exception cref="System.InvalidOperationException">There is none.</exception>
        IProximityEndPoint Get();
        /// <summary>
        /// Gets an end point by its name.
        /// </summary>
        /// <param name="name">The name given to AddEndPoint.</param>
        /// <returns>The end point.</returns>
        /// <exception cref="System.InvalidOperationException">No end point has this name.</exception>
        IProximityEndPoint Get(string name);
    }
}
