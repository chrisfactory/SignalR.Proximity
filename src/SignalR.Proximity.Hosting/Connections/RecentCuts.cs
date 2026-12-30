using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace SignalR.Proximity.Hosting
{
    /// <summary>The cuts made recently, for the connections that were being opened meanwhile.</summary>
    /// <remarks>
    /// A connection may carry the identity of a session that ends while it is being opened: identified before the cut, known here after it.
    /// Hence a number for each cut, and for each request the number of the last cut when it began, before anything identified it.
    /// Except <see cref="Began"/>, everything is called under the lock of the <see cref="ConnectionRegistry"/>.
    /// </remarks>
    internal sealed class RecentCuts
    {
        // Far more than the time to open a connection.
        private static readonly TimeSpan Memory = TimeSpan.FromMinutes(5);
        private static readonly object LastCutKey = new object();

        private readonly Dictionary<Scope, Cut> _cuts = new Dictionary<Scope, Cut>();
        private long _lastCut;

        /// <summary>A request arrives, and nothing has identified it yet.</summary>
        public void Began(HttpContext request)
        {
            // Nothing to write down as long as the application cuts nobody.
            if (Volatile.Read(ref _lastCut) is > 0 and var last)
                request.Items[LastCutKey] = last;
        }

        public void Add(ConnectionTarget target, IReadOnlyCollection<string>? contracts)
        {
            // A connection being opened is in no group yet, and nobody knows its identifier.
            if (target.GroupNames != null || target.ConnectionIds != null)
                return;
            var now = Environment.TickCount64;
            foreach (var old in _cuts.Where(c => now - c.Value.At > Memory.TotalMilliseconds).Select(c => c.Key).ToArray())
                _cuts.Remove(old);
            var cut = new Cut(Interlocked.Increment(ref _lastCut), now);
            foreach (var user in (IEnumerable<string?>?)target.UserNames ?? new string?[] { null })
                foreach (var contract in (IEnumerable<string?>?)contracts ?? new string?[] { null })
                    _cuts[new Scope(user, contract?.ToLowerInvariant(), target.Session)] = cut;
        }

        /// <summary>Whether a connection just opened was cut before it was known.</summary>
        public bool Concern(ClientConnection connection, HttpContext? request)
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
        private readonly record struct Scope(string? User, string? Contract, string? Session);

        private readonly record struct Cut(long Number, long At);
    }
}
