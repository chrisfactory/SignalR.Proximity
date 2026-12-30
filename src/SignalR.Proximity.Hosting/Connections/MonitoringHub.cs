using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>Shows the connections.</summary>
    internal sealed class MonitoringHub : AboutConnectionsHub<IProximityMonitoring>
    {
        public MonitoringHub(ConnectionRegistry connections, ProximityHubRegistry hubs) : base(connections, hubs, nameof(IProximityMonitoring.List)) { }

        protected override string MapMethod => "MapProximityMonitoring";

        protected override Task AnswerAsync(ConnectionTarget target, string[]? contracts) => Connections.ListAsync(target, contracts, Context.ConnectionId);
    }
}
