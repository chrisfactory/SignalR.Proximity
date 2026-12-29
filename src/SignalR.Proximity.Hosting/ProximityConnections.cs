using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <remarks>
    /// A connection may carry the identity of a session that ends while it is being opened: identified before the cut, known here after it.
    /// Hence a number for each cut, and for each request the number of the last cut when it began, before anything identified it.
    /// </remarks>
    internal sealed class ProximityConnections : IProximityConnections, IStartupFilter
    {
        // Far more than the time to open a connection.
        private static readonly TimeSpan Memory = TimeSpan.FromMinutes(5);
        private static readonly object LastCutKey = new object();

        private readonly object _lock = new object();
        private readonly Dictionary<string, Connection> _connections = new Dictionary<string, Connection>();
        private readonly Dictionary<string, Cut> _cuts = new Dictionary<string, Cut>();
        private long _lastCut;

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((HttpContext context, RequestDelegate then) =>
            {
                // Nothing to write down as long as the application cuts nobody.
                if (Volatile.Read(ref _lastCut) is > 0 and var last)
                    context.Items[LastCutKey] = last;
                return then(context);
            });
            next(app);
        };

        public void Opened(HubCallerContext context)
        {
            if (context.UserIdentifier is not { } user || context.Features.Get<LocalParticipant>() != null)
                return;
            var connection = new Connection(context, user);
            lock (_lock)
            {
                if (!_connections.TryAdd(context.ConnectionId, connection))
                    return;
                if (!_cuts.TryGetValue(user, out var cut) || !BeganBefore(cut, context.GetHttpContext()))
                    return;
            }
            connection.Close();
        }

        public void Closed(HubCallerContext context)
        {
            Connection? connection;
            lock (_lock)
                _connections.Remove(context.ConnectionId, out connection);
            connection?.Ended.TrySetResult();
        }

        public Task DisconnectUserAsync(string userIdentifier)
        {
            ArgumentNullException.ThrowIfNull(userIdentifier);
            Connection[] connections;
            lock (_lock)
            {
                var now = Environment.TickCount64;
                foreach (var old in _cuts.Where(c => now - c.Value.At > Memory.TotalMilliseconds).Select(c => c.Key).ToArray())
                    _cuts.Remove(old);
                _cuts[userIdentifier] = new Cut(Interlocked.Increment(ref _lastCut), now);
                connections = _connections.Values.Where(c => c.User == userIdentifier).ToArray();
            }
            foreach (var connection in connections)
                connection.Close();
            return Task.WhenAll(connections.Select(c => c.Ended.Task));
        }

        // Without a request, nothing tells when the connection began.
        private static bool BeganBefore(Cut cut, HttpContext? request) =>
            request != null && !(request.Items.TryGetValue(LastCutKey, out var last) && (long)last! >= cut.Number);

        private readonly record struct Cut(long Number, long At);

        private sealed class Connection
        {
            private readonly HubCallerContext _context;

            public Connection(HubCallerContext context, string user)
            {
                _context = context;
                User = user;
                context.ConnectionAborted.Register(() => Ended.TrySetResult());
            }

            public string User { get; }

            /// <summary>Nothing more is sent.</summary>
            public TaskCompletionSource Ended { get; } = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            public void Close()
            {
                // HubCallerContext.Abort tells the client not to come back.
                if (_context.Features.Get<IConnectionLifetimeNotificationFeature>() is { } lifetime)
                    lifetime.RequestClose();
                else
                    _context.Abort();
            }
        }
    }
}
