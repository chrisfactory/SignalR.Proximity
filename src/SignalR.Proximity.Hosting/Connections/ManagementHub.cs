using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>Acts on the connections.</summary>
    internal sealed class ManagementHub : AboutConnectionsHub<IProximityManagement>
    {
        public ManagementHub(ConnectionRegistry connections, ProximityHubRegistry hubs) : base(connections, hubs, nameof(IProximityManagement.Disconnect)) { }

        protected override string MapMethod => "MapProximityManagement";

        protected override Task AnswerAsync(ConnectionTarget target, string[]? contracts) => Connections.CutAsync(target, contracts);
    }
}
