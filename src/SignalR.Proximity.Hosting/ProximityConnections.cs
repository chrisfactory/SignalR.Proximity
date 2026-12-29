using System;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    internal sealed class ProximityConnections : IProximityConnections
    {
        private readonly ConnectionRegistry _registry;

        public ProximityConnections(ConnectionRegistry registry) => _registry = registry;

        public Task DisconnectUserAsync(string userIdentifier)
        {
            ArgumentNullException.ThrowIfNull(userIdentifier);
            return _registry.CutAsync(userIdentifier);
        }
    }
}
