using System;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    /// <summary>
    /// Defines a notifier for a specific contract.
    /// </summary>
    /// <typeparam name="TContract">The contract type.</typeparam>
    public interface INotifier<TContract>
    {
        /// <summary>
        /// Creates a caller for the specified scope.
        /// </summary>
        /// <param name="scope">The scope definition.</param>
        /// <returns>A notifier caller.</returns>
        INotifierCaller<TContract> CreateCaller(NotifierScopeDefinition scope);
    }

    /// <summary>
    /// Defines a caller that can notify clients using a contract.
    /// </summary>
    /// <typeparam name="TContract">The contract type.</typeparam>
    public interface INotifierCaller<TContract>
    {
        /// <summary>
        /// Sends the calls made by the action without waiting for the server. They leave in the background, in the order of the calls.
        /// Errors go to the logger of the application, or to the one given to SetLogger when the connection starts.
        /// </summary>
        /// <param name="action">The action to invoke on the contract.</param>
        /// <returns>A completed task: the notification has not necessarily left.</returns>
        Task NotifyAsync(Action<TContract> action);

        /// <summary>
        /// Same as the other overload, with an asynchronous action: its calls are sent together once it is over, after what was sent meanwhile.
        /// </summary>
        /// <param name="action">The action to invoke on the contract.</param>
        /// <returns>A task that ends with the action, and fails when the action itself fails: nothing is then sent.</returns>
        Task NotifyAsync(Func<TContract, Task> action);

        /// <summary>
        /// Sends the calls made by the action, after everything the connection was asked to send before, and waits for the server to process them.
        /// </summary>
        /// <param name="action">The action to invoke on the contract.</param>
        /// <returns>A task that fails when the connection is closed or when the server refuses the call.</returns>
        Task NotifyAndWaitAsync(Action<TContract> action);

        /// <summary>
        /// Same as the other overload, with an asynchronous action: its calls are sent together once it is over, after what was sent meanwhile.
        /// </summary>
        /// <param name="action">The action to invoke on the contract.</param>
        /// <returns>A task that fails when the action fails, when the connection is closed or when the server refuses the call.</returns>
        Task NotifyAndWaitAsync(Func<TContract, Task> action);

        /// <summary>
        /// For a state that changes often, such as a progress: sends no more than one call per delay, the latest. The first one leaves at once, and the last one always arrives.
        /// </summary>
        /// <remarks>
        /// A call only replaces the one that waits on the same connection, for the same targets, with the same method and the same key. When the connection is cut, the latest
        /// leaves once it is back. When the cut hides whether it had arrived, it leaves again: it may arrive twice, even after a message sent since. If the connection does not come back,
        /// or is not started, the error goes to the logger. <c>StopAsync</c> sends what waits. What is sent to the same targets without <c>AtMostEvery</c> does not overtake what waits: send the end of a progress so. Two methods that both have a delay keep no order between them.
        /// </remarks>
        /// <param name="delay">The shortest time between two calls, up to 24 days.</param>
        /// <param name="key">What the call is about, when the same method tells the state of several things: the file of a progress, for instance.</param>
        /// <returns>A caller for <c>NotifyAsync</c>. Its <c>NotifyAndWaitAsync</c> is refused: a call that is replaced has no result.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The delay is not positive, or is too long.</exception>
        INotifierCaller<TContract> AtMostEvery(TimeSpan delay, string? key = null);
    }
}
