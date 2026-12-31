using System.Threading.Tasks;

namespace SignalR.Proximity
{
    /// <summary>
    /// Defines a client for handling callbacks of a contract.
    /// </summary>
    /// <typeparam name="TContract">The contract type.</typeparam>
    public interface IClient<TContract>
    {
        /// <summary>
        /// Attaches an implementation instance to handle contract callbacks. Attaching it again changes nothing. An error of a method goes to the logger.
        /// </summary>
        /// <typeparam name="T">The type of the instance, must implement the contract.</typeparam>
        /// <param name="instance">The instance to attach.</param>
        void Attach<T>(T instance) where T : class, TContract;

        /// <summary>
        /// Detaches an implementation instance: it no longer receives anything.
        /// </summary>
        /// <typeparam name="T">The type of the instance, must implement the contract.</typeparam>
        /// <param name="instance">The instance to detach.</param>
        void Detach<T>(T instance) where T : class, TContract;

        /// <summary>
        /// Joins the specified groups. Fails when the connection is closed or when the server refuses a group.
        /// A connection that comes back by itself after a cut joins them again.
        /// </summary>
        /// <param name="groups">The groups to join.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        Task JoinGroupsAsync(params string[] groups);

        /// <summary>
        /// Quits the specified groups. Fails when the connection is closed.
        /// </summary>
        /// <param name="groups">The groups to quit.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        Task QuitGroupsAsync(params string[] groups);
    }
}
