using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>Acts on the connections.</summary>
    internal sealed class ManagementHub : AboutConnectionsHub<IProximityManagement>
    {
        private readonly ServerCuts _others;

        public ManagementHub(ConnectionRegistry connections, ProximityHubRegistry hubs, ServerCuts others) : base(connections, hubs, nameof(IProximityManagement.Disconnect)) => _others = others;

        protected override string MapMethod => "MapProximityManagement";

        protected override Task AnswerAsync(ConnectionTarget target, string[]? contracts) =>
            Task.WhenAll(Connections.CutAsync(target, contracts), _others.TellAsync(target, contracts));
    }
}
