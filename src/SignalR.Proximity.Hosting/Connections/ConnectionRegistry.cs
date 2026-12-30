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

        /// <summary>Ends once the connection is known or, when it was cut while it was being opened, once it receives nothing more.</summary>
        public Task OpenedAsync(HubCallerContext context, string contract, Func<HubCallerContext, string?>? readSession)
        {
            if (context.Features.Get<LocalParticipant>() != null)
                return Task.CompletedTask;
            ClientConnection? connection = new ClientConnection(context, contract, readSession);
            lock (_lock)
            {
                if (!_connections.TryAdd(context.ConnectionId, connection))
                    return Task.CompletedTask;
                // Under the lock, as whatever tells the connections: those who monitor receive it in this order.
                _feed.Connected(connection);
                if (!_cuts.ConcernOpening(connection, context.GetHttpContext()))
                    connection = null;
            }
            context.OnEnded(() => Closed(context));
            return CloseAsync(connection);
        }

        public void Closed(HubCallerContext context)
        {
            ClientConnection? connection;
            lock (_lock)
                if (_connections.Remove(context.ConnectionId, out connection))
                    _feed.Disconnected(connection);
            connection?.Ended.TrySetResult();
        }

        /// <summary>What to give to <see cref="JoiningAsync"/>, before deciding whether the client may join.</summary>
        public long LastCut => _cuts.Last;

        /// <summary>A client is about to join a group. When the group was cut since <paramref name="lastCut"/>, ends once the client receives nothing more.</summary>
        public Task JoiningAsync(string connectionId, string group, long lastCut)
        {
            ClientConnection? connection;
            lock (_lock)
                if (_connections.TryGetValue(connectionId, out connection))
                {
                    connection.Groups.Add(group);
                    if (!_cuts.ConcernJoining(connection, group, lastCut))
                        connection = null;
                }
            return CloseAsync(connection);
        }

        private static Task CloseAsync(params ClientConnection?[] connections)
        {
            foreach (var connection in connections)
                connection?.Close();
            return Task.WhenAll(connections.Select(c => c?.Ended.Task ?? Task.CompletedTask));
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
        public Task CutAsync(ConnectionTarget target, IReadOnlyCollection<string>? contracts)
        {
            ClientConnection[] connections;
            lock (_lock)
            {
                _cuts.Add(target, contracts);
                connections = Find(target, contracts);
            }
            return CloseAsync(connections);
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
