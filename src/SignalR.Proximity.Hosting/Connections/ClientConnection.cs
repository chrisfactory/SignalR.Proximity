using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.SignalR;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>An open connection of a client.</summary>
    internal sealed class ClientConnection
    {
        private readonly HubCallerContext _context;

        public ClientConnection(HubCallerContext context, string contract, string? session)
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
