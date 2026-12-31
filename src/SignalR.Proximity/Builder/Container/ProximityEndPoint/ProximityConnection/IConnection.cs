using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    /// <summary>
    /// Represents a connection bound to a contract.
    /// </summary>
    /// <typeparam name="TContract">The contract type.</typeparam>
    public interface IConnection<TContract>
    {
        /// <summary>
        /// Gets the notifier for sending notifications.
        /// </summary>
        INotifier<TContract> Notifier { get; }

        /// <summary>
        /// Gets the client for handling incoming requests.
        /// </summary>
        IClient<TContract> Client { get; }


        /// <summary>
        /// Gets the connection ID.
        /// </summary>
        string? ConnectionId { get; }

        /// <summary>
        /// Gets the state of the connection. It is connected once ready to use: the server can reach it and, after a cut, its groups are joined again.
        /// </summary>
        HubConnectionState State { get; }

        /// <summary>
        /// Calls back each time the connection is ready to use: the first time, then after each cut. What was sent meanwhile is lost: this is the time to read it again.
        /// An error of the callback goes to the logger.
        /// </summary>
        /// <param name="callback">The callback. It runs in the background.</param>
        /// <returns>The subscription, to dispose to end it.</returns>
        IDisposable OnConnected(Action callback);

        /// <inheritdoc cref="OnConnected(Action)"/>
        IDisposable OnConnected(Func<Task> callback);

        /// <summary>
        /// Calls back each time the state of the connection changes. An error of the callback goes to the logger.
        /// </summary>
        /// <param name="callback">The callback, given the new state. It runs in the background.</param>
        /// <returns>The subscription, to dispose to end it.</returns>
        IDisposable OnStateChanged(Action<HubConnectionState> callback);

        /// <inheritdoc cref="OnStateChanged(Action{HubConnectionState})"/>
        IDisposable OnStateChanged(Func<HubConnectionState, Task> callback);

        /// <summary>
        /// Calls back when the server answers that it does not accept the connection: at a start, or when it comes back after a cut.
        /// With KeepConnected the attempts then end, and StartAsync starts anew. Otherwise the retry policy goes on, and this is told once.
        /// Without any callback, the refusal goes to the logger. An error of the callback goes there too.
        /// </summary>
        /// <param name="callback">The callback, given the answer of the server. It runs in the background.</param>
        /// <returns>The subscription, to dispose to end it.</returns>
        IDisposable OnRefused(Action<ConnectionRefusal> callback);

        /// <inheritdoc cref="OnRefused(Action{ConnectionRefusal})"/>
        IDisposable OnRefused(Func<ConnectionRefusal, Task> callback);

        /// <summary>
        /// Starts the connection, and waits until the server can reach it. An attempt that fails, or that the server leaves without answer, is followed by the next one of the retry policy.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>True if connected successfully, false otherwise: the retry policy has given up, the server refuses and KeepConnected is chosen, StopAsync has ended the attempts, or the token is cancelled.</returns>
        Task<bool> StartAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Sends what is left, then stops the connection.
        /// </summary>
        /// <param name="cancellationToken">Ends the wait for what is left. Without it, the wait ends when nothing has left for five seconds.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        Task StopAsync(CancellationToken cancellationToken = default);
    }
}
