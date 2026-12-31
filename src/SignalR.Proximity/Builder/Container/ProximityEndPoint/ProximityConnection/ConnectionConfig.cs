using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    /// <summary>
    /// The settings of a connection, given when it starts.
    /// </summary>
    public sealed class ConnectionConfig
    {
        internal ConnectionConfig(SendQueue queue) => Notifier = new NotifierConfig(queue);

        /// <summary>
        /// Gets the settings of the notifier of the connection.
        /// </summary>
        public NotifierConfig Notifier { get; }
    }

    /// <summary>
    /// The settings of a notifier.
    /// </summary>
    public sealed class NotifierConfig
    {
        private readonly SendQueue _queue;

        internal NotifierConfig(SendQueue queue) => _queue = queue;

        /// <summary>
        /// Writes to this logger, instead of the one of the application, every error of the connection that nobody awaits:
        /// those of NotifyAsync, of the receivers and of the callbacks, a refusal that no OnRefused receives, a group that cannot be joined again.
        /// </summary>
        /// <param name="logger">The logger.</param>
        /// <returns>The settings.</returns>
        public NotifierConfig SetLogger(ILogger logger)
        {
            ArgumentNullException.ThrowIfNull(logger);
            _queue.SetLogger(logger);
            return this;
        }

        /// <summary>
        /// Gives to a callback, instead of the logger of the application, every error of the connection that nobody awaits:
        /// those of NotifyAsync, of the receivers and of the callbacks, a refusal that no OnRefused receives, a group that cannot be joined again.
        /// </summary>
        /// <param name="onError">The callback. It runs in the background, for one error at a time.</param>
        /// <returns>The settings.</returns>
        public NotifierConfig SetLogger(Action<Exception> onError)
        {
            ArgumentNullException.ThrowIfNull(onError);
            _queue.SetLogger(onError);
            return this;
        }
    }

    /// <summary>
    /// Starts a connection with settings.
    /// </summary>
    public static class ConnectionStartExtensions
    {
        /// <summary>
        /// Starts the connection with settings, which apply before it opens and until others replace them.
        /// </summary>
        /// <typeparam name="TContract">The contract type.</typeparam>
        /// <param name="connection">The connection.</param>
        /// <param name="configure">Chooses the settings.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>True if connected successfully, false otherwise.</returns>
        public static Task<bool> StartAsync<TContract>(this IConnection<TContract> connection, Action<ConnectionConfig> configure, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(connection);
            ArgumentNullException.ThrowIfNull(configure);
            if (!(connection is Connection<TContract> known))
                throw new NotSupportedException($"'{connection.GetType()}' does not support settings: only the connections given by IProximityEndPoint do.");
            configure(new ConnectionConfig(known.Queue));
            return connection.StartAsync(cancellationToken);
        }
    }
}
