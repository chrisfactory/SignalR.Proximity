using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>Shows the connections.</summary>
    internal sealed class MonitoringHub : AboutConnectionsHub<IProximityMonitoring>
    {
        private readonly MonitoringFeed _feed;

        public MonitoringHub(ConnectionRegistry connections, ProximityHubRegistry hubs, MonitoringFeed feed) : base(connections, hubs, nameof(IProximityMonitoring.List)) => _feed = feed;

        protected override string MapMethod => "MapProximityMonitoring";

        public override async Task OnConnectedAsync()
        {
            await base.OnConnectedAsync();
            _feed.Open(Context);
        }

        protected override Task AnswerAsync(ConnectionTarget target, string[]? contracts) => Connections.ListAsync(target, contracts, Context.ConnectionId);
    }
}
