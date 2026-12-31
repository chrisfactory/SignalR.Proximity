using System.Collections.Generic;

namespace SignalR.Proximity.Hosting
{
    /// <summary>Whose connections to show or to cut.</summary>
    internal sealed record ConnectionTarget
    {
        public static readonly ConnectionTarget Everyone = new ConnectionTarget();

        public IReadOnlyCollection<string>? UserNames { get; private init; }

        public IReadOnlyCollection<string>? GroupNames { get; private init; }

        public IReadOnlyCollection<string>? ConnectionIds { get; private init; }

        public static ConnectionTarget Of(IReadOnlyCollection<string>? users, IReadOnlyCollection<string>? groups, IReadOnlyCollection<string>? connectionIds) =>
            new ConnectionTarget { UserNames = users, GroupNames = groups, ConnectionIds = connectionIds };

        public static ConnectionTarget Users(IReadOnlyCollection<string> names) => new ConnectionTarget { UserNames = names };

        public static ConnectionTarget Groups(IReadOnlyCollection<string> names) => new ConnectionTarget { GroupNames = names };

        public static ConnectionTarget Clients(IReadOnlyCollection<string> connectionIds) => new ConnectionTarget { ConnectionIds = connectionIds };
    }
}
