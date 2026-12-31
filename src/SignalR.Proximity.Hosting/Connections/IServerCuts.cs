namespace SignalR.Proximity.Hosting
{
    /// <summary>What a server tells the others, through the messages that SignalR shares between them.</summary>
    internal interface IServerCuts
    {
        void Cut(string[]? users, string[]? groups, string[]? connectionIds, string[]? contracts);
    }

    /// <summary>Never mapped: no client can reach it.</summary>
    internal sealed class ServerCutsHub : ProximityHub<IServerCuts>, IAboutConnectionsHub { }
}
