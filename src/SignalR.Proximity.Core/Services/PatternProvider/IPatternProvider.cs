namespace SignalR.Proximity
{
    /// <summary>
    /// Chooses the path of a hub.
    /// </summary>
    public interface IPatternProvider
    {
        /// <summary>
        /// Gives the path of the hub, the same on the server and on its clients.
        /// </summary>
        /// <returns>The path, which starts with a slash.</returns>
        string GetPattern();
    }
}
