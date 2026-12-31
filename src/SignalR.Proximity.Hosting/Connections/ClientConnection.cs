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
        private readonly string? _transport;

        public ClientConnection(HubCallerContext opening, string contract)
        {
            var context = new CurrentCallerContext(opening);
            _context = context;
            Contract = contract;
            _transport = context.Features.Get<IHttpTransportFeature>()?.TransportType.ToString();
        }

        public string Id => _context.ConnectionId;

        public string? User => _context.UserIdentifier;

        public string Contract { get; }

        public DateTimeOffset OpenedAt { get; } = DateTimeOffset.UtcNow;

        public HashSet<string> Groups { get; } = new HashSet<string>();

        /// <summary>Nothing more is sent.</summary>
        public TaskCompletionSource Ended { get; } = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>As it is now. Written later: a client may have joined many groups.</summary>
        public Lazy<ProximityConnectionInfo> Describe()
        {
            var (user, groups) = (User, Groups.ToArray());
            return new Lazy<ProximityConnectionInfo>(() => new ProximityConnectionInfo
            {
                ConnectionId = _context.ConnectionId,
                UserIdentifier = user,
                Contract = Contract,
                ConnectedAt = OpenedAt,
                Groups = groups.OrderBy(g => g, StringComparer.Ordinal).ToArray(),
                Transport = _transport,
            });
        }

        /// <summary>Whether it was asked to close.</summary>
        public bool IsCut { get; private set; }

        public void Close()
        {
            IsCut = true;
            _context.Close();
        }
    }
}
