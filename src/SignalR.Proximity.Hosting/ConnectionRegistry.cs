using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.SignalR;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>Whose connections to cut.</summary>
    internal sealed record CutTarget
    {
        public static readonly CutTarget Everyone = new CutTarget();

        public IReadOnlyCollection<string>? UserNames { get; private init; }

        public IReadOnlyCollection<string>? GroupNames { get; private init; }

        public IReadOnlyCollection<string>? ConnectionIds { get; private init; }

        public string? Session { get; init; }

        public static CutTarget Users(IReadOnlyCollection<string> names) => new CutTarget { UserNames = names };

        public static CutTarget Groups(IReadOnlyCollection<string> names) => new CutTarget { GroupNames = names };

        public static CutTarget Clients(IReadOnlyCollection<string> connectionIds) => new CutTarget { ConnectionIds = connectionIds };
    }

    /// <summary>The open connections of the clients to the hubs of this program, and the cuts made recently.</summary>
    /// <remarks>
    /// A connection may carry the identity of a session that ends while it is being opened: identified before the cut, known here after it.
    /// Hence a number for each cut, and for each request the number of the last cut when it began, before anything identified it.
    /// </remarks>
    internal sealed class ConnectionRegistry
    {
        // Far more than the time to open a connection.
        private static readonly TimeSpan Memory = TimeSpan.FromMinutes(5);
        private static readonly object LastCutKey = new object();

        private readonly object _lock = new object();
        private readonly Dictionary<string, Connection> _connections = new Dictionary<string, Connection>();
        private readonly Dictionary<CutScope, Cut> _cuts = new Dictionary<CutScope, Cut>();
        private readonly MonitoringFeed _feed;
        private readonly ProximityHubRegistry _hubs;
        private long _lastCut;

        public ConnectionRegistry(MonitoringFeed feed, ProximityHubRegistry hubs)
        {
            _feed = feed;
            _hubs = hubs;
        }

        public bool HasSessions => ReadSession != null;

        private Func<HubCallerContext, string?>? ReadSession => _hubs.FindOptions(typeof(ManagementHub))?.Session;

        /// <summary>A request arrives, and nothing has identified it yet.</summary>
        public void Began(HttpContext request)
        {
            // Nothing to write down as long as the application cuts nobody.
            if (Volatile.Read(ref _lastCut) is > 0 and var last)
                request.Items[LastCutKey] = last;
        }

        public void Opened(HubCallerContext context, string contract)
        {
            if (context.Features.Get<LocalParticipant>() != null)
                return;
            var connection = new Connection(context, contract, ReadSession?.Invoke(context));
            lock (_lock)
            {
                if (!_connections.TryAdd(context.ConnectionId, connection))
                    return;
                // Under the lock, as whatever tells the connections: those who monitor receive it in this order.
                _feed.Connected(connection.Describe);
                if (!IsCut(connection, context.GetHttpContext()))
                    return;
            }
            connection.Close();
        }

        public void Closed(HubCallerContext context)
        {
            Connection? connection;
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
        public async Task CutAsync(CutTarget target, IReadOnlyCollection<string>? contracts)
        {
            Connection[] connections;
            lock (_lock)
            {
                // A connection being opened is in no group yet, and nobody knows its identifier.
                if (target.GroupNames == null && target.ConnectionIds == null)
                    Remember(target.UserNames?.Distinct(), contracts?.Distinct(StringComparer.OrdinalIgnoreCase), target.Session);
                connections = Find(target, contracts);
            }
            foreach (var connection in connections)
                connection.Close();
            await Task.WhenAll(connections.Select(c => c.Ended.Task));
        }

        /// <summary>Sends the connections of a target, the oldest first, to the one who asks.</summary>
        public Task ListAsync(CutTarget target, IReadOnlyCollection<string>? contracts, string asker)
        {
            lock (_lock)
                return _feed.Listed(asker, Find(target, contracts).OrderBy(c => c.OpenedAt).Select(c => c.Describe()).ToArray());
        }

        private Connection[] Find(CutTarget target, IReadOnlyCollection<string>? contracts)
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

        private void Remember(IEnumerable<string?>? users, IEnumerable<string?>? contracts, string? session)
        {
            var now = Environment.TickCount64;
            foreach (var old in _cuts.Where(c => now - c.Value.At > Memory.TotalMilliseconds).Select(c => c.Key).ToArray())
                _cuts.Remove(old);
            var cut = new Cut(Interlocked.Increment(ref _lastCut), now);
            foreach (var user in users ?? new string?[] { null })
                foreach (var contract in contracts ?? new string?[] { null })
                    _cuts[new CutScope(user, contract?.ToLowerInvariant(), session)] = cut;
        }

        private bool IsCut(Connection connection, HttpContext? request)
        {
            // Without a request, nothing tells when the connection began.
            if (_cuts.Count == 0 || request == null)
                return false;
            var began = request.Items.TryGetValue(LastCutKey, out var last) ? (long)last! : 0;
            return _cuts.Any(c => c.Value.Number > began
                && (c.Key.User ?? connection.User) == connection.User
                && (c.Key.Contract ?? connection.Contract) == connection.Contract
                && (c.Key.Session ?? connection.Session) == connection.Session);
        }

        /// <summary>Null stands for every user, every contract or every session.</summary>
        private readonly record struct CutScope(string? User, string? Contract, string? Session);

        private readonly record struct Cut(long Number, long At);

        private sealed class Connection
        {
            private readonly HubCallerContext _context;

            public Connection(HubCallerContext context, string contract, string? session)
            {
                Session = session;
                _context = context;
                Contract = contract;
                context.ConnectionAborted.Register(() => Ended.TrySetResult());
            }

            public string Id => _context.ConnectionId;

            public string? User => _context.UserIdentifier;

            public string? Session { get; }

            public string Contract { get; }

            public DateTimeOffset OpenedAt { get; } = DateTimeOffset.UtcNow;

            public HashSet<string> Groups { get; } = new HashSet<string>();

            /// <summary>Nothing more is sent.</summary>
            public TaskCompletionSource Ended { get; } = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            public ProximityConnectionInfo Describe() => new ProximityConnectionInfo
            {
                ConnectionId = _context.ConnectionId,
                User = User,
                Contract = Contract,
                ConnectedAt = OpenedAt,
                Groups = Groups.OrderBy(g => g, StringComparer.Ordinal).ToArray(),
                Transport = _context.Features.Get<IHttpTransportFeature>()?.TransportType.ToString(),
            };

            /// <summary>Whether it was asked to close.</summary>
            public bool IsCut { get; private set; }

            public void Close()
            {
                IsCut = true;
                // HubCallerContext.Abort tells the client not to come back.
                if (_context.Features.Get<IConnectionLifetimeNotificationFeature>() is { } lifetime)
                    lifetime.RequestClose();
                else
                    _context.Abort();
            }
        }
    }
}
