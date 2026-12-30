using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>Acts on the connections.</summary>
    internal sealed class ManagementHub : AboutConnectionsHub<IProximityManagement>
    {
        public ManagementHub(ConnectionRegistry connections, ProximityHubRegistry hubs) : base(connections, hubs, nameof(IProximityManagement.Disconnect)) { }

        private static readonly string SessionKey = KeyOf(nameof(IProximityManagement.DisconnectSession), typeof(string));

        protected override string MapMethod => "MapProximityManagement";

        protected override Task AnswerAsync(ConnectionTarget target, string[]? contracts) => Connections.CutAsync(target, contracts);

        protected override Task AskAsync(ProximityHubRequest request, object[] metaArgs)
        {
            if (request.Argument != SessionKey)
                return base.AskAsync(request, metaArgs);
            if (Hubs.ReadSession == null)
                throw Refuse("the hub does not know the sessions, give MapProximityManagement the way to read them");
            // Text, whatever the protocol of the connection is.
            var session = metaArgs is { Length: 1 } ? metaArgs[0]?.ToString() : null;
            if (string.IsNullOrEmpty(session))
                throw Refuse("the session is empty");
            return Connections.CutAsync(ReadTarget(request.Scope) with { Session = session }, null);
        }
    }
}
