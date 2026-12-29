using System.Threading;

namespace SignalR.Proximity
{
    /// <summary>
    /// Who sent the message being received, according to the hub: the sender cannot choose what is written here.
    /// </summary>
    public sealed class ProximitySender
    {
        private static readonly AsyncLocal<ProximitySender?> _current = new AsyncLocal<ProximitySender?>();

        internal ProximitySender(string connectionId, string? userIdentifier)
        {
            ConnectionId = connectionId;
            UserIdentifier = userIdentifier;
        }

        /// <summary>
        /// Gets the sender of the message, while a method of the contract runs. It is only known by the connections of a local end point,
        /// and is null everywhere else.
        /// </summary>
        public static ProximitySender? Current
        {
            get => _current.Value;
            internal set => _current.Value = value;
        }

        /// <summary>
        /// Gets the connection of the sender, usable with ToClients.
        /// </summary>
        public string ConnectionId { get; }

        /// <summary>
        /// Gets the authenticated user, as given by the IUserIdProvider of the hub and usable with ToUsers. Null when the sender is anonymous.
        /// </summary>
        public string? UserIdentifier { get; }
    }
}
