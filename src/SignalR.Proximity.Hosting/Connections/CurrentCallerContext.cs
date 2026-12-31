using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// A connection with its identity of the moment. SignalR gives a new context when the authentication is refreshed: the one of the opening keeps the old identity.
    /// </summary>
    internal sealed class CurrentCallerContext : HubCallerContext
    {
        private readonly HubCallerContext _opening;

        public CurrentCallerContext(HubCallerContext opening) => _opening = opening;

        public override ClaimsPrincipal? User => _opening.Features.Get<IConnectionUserFeature>()?.User ?? _opening.User;

        public override string ConnectionId => _opening.ConnectionId;

        public override string? UserIdentifier => _opening.UserIdentifier;

        public override IDictionary<object, object?> Items => _opening.Items;

        public override IFeatureCollection Features => _opening.Features;

        public override CancellationToken ConnectionAborted => _opening.ConnectionAborted;

        public override void Abort() => _opening.Abort();
    }
}
