using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace SignalR.Proximity.Hosting
{
    /// <summary>The cuts made recently, for the connections that were being opened, or joining a group, meanwhile.</summary>
    /// <remarks>
    /// A connection may carry the identity of a session that ends while it is being opened: identified before the cut, known here after it.
    /// Hence a number for each cut, and for each request the number of the last cut when it began, before anything identified it.
    /// Except <see cref="Began"/> and <see cref="Last"/>, everything is called under the lock of the <see cref="ConnectionRegistry"/>.
    /// </remarks>
    internal sealed class RecentCuts
    {
        // Far more than the time to open a connection.
        private static readonly TimeSpan Memory = TimeSpan.FromMinutes(5);
        private static readonly object LastCutKey = new object();
        private static readonly object None = 0L;

        private readonly Dictionary<Scope, Cut> _cuts = new Dictionary<Scope, Cut>();
        private long _lastCut;

        /// <summary>The number of the last cut.</summary>
        public long Last => Volatile.Read(ref _lastCut);

        /// <summary>A request arrives, and nothing has identified it yet.</summary>
        public void Began(HttpContext request) => request.Items[LastCutKey] = Last is > 0 and var last ? last : None;

        public void Add(ConnectionTarget target, IReadOnlyCollection<string>? contracts)
        {
            // Nobody knows the identifier of a connection being opened.
            if (target.ConnectionIds != null)
                return;
            var now = Environment.TickCount64;
            foreach (var old in _cuts.Where(c => !IsRecent(c.Value, now)).Select(c => c.Key).ToArray())
                _cuts.Remove(old);
            var cut = new Cut(Interlocked.Increment(ref _lastCut), now);
            foreach (var user in OrAny(target.UserNames))
                foreach (var contract in OrAny(contracts))
                    foreach (var group in OrAny(target.GroupNames))
                        _cuts[new Scope(user, contract?.ToLowerInvariant(), target.Session, group)] = cut;
        }

        /// <summary>Whether a connection just opened was cut before it was known.</summary>
        public bool ConcernOpening(ClientConnection connection, HttpContext? request) =>
            // Without the mark, nothing tells when the connection began. It is in no group yet.
            _cuts.Count > 0 && request?.Items.TryGetValue(LastCutKey, out var last) == true && Concern(connection, null, (long)last!);

        /// <summary>Whether a group was cut while a client was joining it.</summary>
        public bool ConcernJoining(ClientConnection connection, string group, long since) => Last > since && Concern(connection, group, since);

        private bool Concern(ClientConnection connection, string? group, long since)
        {
            var now = Environment.TickCount64;
            return _cuts.Any(c => c.Value.Number > since && IsRecent(c.Value, now)
                && c.Key.Group == group
                && (c.Key.User ?? connection.User) == connection.User
                && (c.Key.Contract ?? connection.Contract) == connection.Contract
                && (c.Key.Session ?? connection.Session) == connection.Session);
        }

        private static bool IsRecent(Cut cut, long now) => now - cut.At <= Memory.TotalMilliseconds;

        private static IEnumerable<string?> OrAny(IReadOnlyCollection<string>? names) => (IEnumerable<string?>?)names ?? new string?[] { null };

        /// <summary>Null stands for every user, every contract or every session, and for no group.</summary>
        private readonly record struct Scope(string? User, string? Contract, string? Session, string? Group);

        private readonly record struct Cut(long Number, long At);
    }
}
