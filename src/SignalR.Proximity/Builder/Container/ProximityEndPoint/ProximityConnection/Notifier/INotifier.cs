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
    }
}
