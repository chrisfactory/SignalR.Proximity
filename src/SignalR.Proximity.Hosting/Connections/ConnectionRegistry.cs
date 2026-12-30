using Microsoft.AspNetCore.SignalR;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>The open connections of the clients to the hubs of this program: shows them and cuts them.</summary>
    internal sealed class ConnectionRegistry
    {
        private readonly object _lock = new object();
        private readonly Dictionary<string, ClientConnection> _connections = new Dictionary<string, ClientConnection>();
        private readonly RecentCuts _cuts;
        private readonly MonitoringFeed _feed;

        public ConnectionRegistry(MonitoringFeed feed, RecentCuts cuts)
        {
            _feed = feed;
            _cuts = cuts;
        }

        public void Opened(HubCallerContext context, string contract, Func<HubCallerContext, string?>? readSession)
        {
            if (context.Features.Get<LocalParticipant>() != null)
                return;
            var connection = new ClientConnection(context, contract, readSession?.Invoke(context));
            lock (_lock)
            {
                if (!_connections.TryAdd(context.ConnectionId, connection))
                    return;
                // Under the lock, as whatever tells the connections: those who monitor receive it in this order.
                _feed.Connected(connection.Describe);
                if (!_cuts.Concern(connection, context.GetHttpContext()))
                    return;
            }
            connection.Close();
        }

        public void Closed(HubCallerContext context)
        {
            ClientConnection? connection;
            lock (_lock)
                if (_connections.Remove(context.ConnectionId, out connection))
                    _feed.Disconnected(connection.Describe, connection.IsCut);
            connection?.Ended.TrySetResult();
        }

        public void Joined(string connectionId, string group)
        {
            lock (_lock)
                if (_connections.TryGetValue(connectionId, out var connection))
                    connection.Groups.Add(group);
        }

        public void Quitted(string connectionId, string group)
        {
            lock (_lock)
                if (_connections.TryGetValue(connectionId, out var connection))
                    connection.Groups.Remove(group);
        }

        /// <summary>Cuts the connections of a target. Once it ends, they receive nothing more.</summary>
        /// <param name="target">Whose connections.</param>
        /// <param name="contracts">On which contracts, null for all.</param>
        public async Task CutAsync(ConnectionTarget target, IReadOnlyCollection<string>? contracts)
        {
            ClientConnection[] connections;
            lock (_lock)
            {
                _cuts.Add(target, contracts);
                connections = Find(target, contracts);
            }
            foreach (var connection in connections)
                connection.Close();
            await Task.WhenAll(connections.Select(c => c.Ended.Task));
        }

        /// <summary>Sends the connections of a target, the oldest first, to the one who asks.</summary>
        public Task ListAsync(ConnectionTarget target, IReadOnlyCollection<string>? contracts, string asker)
        {
            lock (_lock)
                return _feed.Listed(asker, Find(target, contracts).OrderBy(c => c.OpenedAt).Select(c => c.Describe()).ToArray());
        }

        private ClientConnection[] Find(ConnectionTarget target, IReadOnlyCollection<string>? contracts)
        {
            var (users, groups) = (target.UserNames?.ToHashSet(), target.GroupNames?.ToHashSet());
            var names = contracts?.ToHashSet(StringComparer.OrdinalIgnoreCase);
            return _connections.Values.Where(c =>
                names?.Contains(c.Contract) != false
                && (target.Session == null || target.Session == c.Session)
                && target.ConnectionIds?.Contains(c.Id) != false
                && (users == null || c.User != null && users.Contains(c.User))
                && (groups == null || c.Groups.Overlaps(groups))).ToArray();
        }
    }
}
