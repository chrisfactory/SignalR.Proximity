using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.SignalR;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>An open connection of a client.</summary>
    internal sealed class ClientConnection
    {
        private readonly HubCallerContext _context;
        private readonly string? _transport;
        private readonly Func<HubCallerContext, string?>? _readSession;
        private ClaimsPrincipal? _identity;
        private string? _session;

        public ClientConnection(HubCallerContext opening, string contract, Func<HubCallerContext, string?>? readSession)
        {
            var context = new CurrentCallerContext(opening);
            _context = context;
            Contract = contract;
            _readSession = readSession;
            _transport = context.Features.Get<IHttpTransportFeature>()?.TransportType.ToString();
            _identity = context.User;
            _session = readSession?.Invoke(context);
        }

        public string Id => _context.ConnectionId;

        public string? User => _context.UserIdentifier;

        public string? Session
        {
            get
            {
                // SignalR replaces the identity when the application lets a connection refresh its authentication.
                if (_readSession != null && !ReferenceEquals(_identity, _context.User))
                {
                    _session = _readSession(_context);
                    _identity = _context.User;
                }
                return _session;
            }
        }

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
