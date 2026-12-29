using Microsoft.AspNetCore.SignalR;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// The connections of the clients to the hubs of this program, whatever their contract.
    /// </summary>
    public interface IProximityConnections
    {
        /// <summary>
        /// Cuts the connections of a user, as after a sign-out or when an account is blocked.
        /// Once the task ends, they receive nothing more. One that was still being opened is cut as soon as it opens. The clients come back by themselves, with the session they have by then:
        /// end the old session first, so that the application refuses it.
        /// </summary>
        /// <param name="userIdentifier">The identifier given by the <see cref="IUserIdProvider"/> of the application.</param>
        /// <remarks>
        /// Only this server is concerned, not the others that share a backplane with it.
        /// The local connections of the program are never cut.
        /// </remarks>
        Task DisconnectUserAsync(string userIdentifier);
    }
}
