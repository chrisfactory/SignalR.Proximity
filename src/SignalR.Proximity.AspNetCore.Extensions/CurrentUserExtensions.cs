using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using System;

namespace SignalR.Proximity
{
    /// <summary>
    /// Targets the user of the web request being served.
    /// </summary>
    public static class CurrentUserExtensions
    {
        /// <summary>
        /// Targets all the connections of the user who makes the current web request, as <c>ToUsers</c> with their identifier.
        /// The identifier is the one the <see cref="IUserIdProvider"/> of the application gives for this request. It is read now, not when the message leaves.
        /// </summary>
        /// <typeparam name="TContract">The type of the contract.</typeparam>
        /// <param name="source">The notifier.</param>
        /// <returns>The notifier caller.</returns>
        /// <exception cref="InvalidOperationException">There is no current web request, as in a background service, or it has no user.</exception>
        public static INotifierCaller<TContract> ToCurrentUser<TContract>(this INotifier<TContract> source)
        {
            var request = new HttpContextAccessor().HttpContext
                ?? throw new InvalidOperationException("ToCurrentUser() needs a web request being served, and services.AddHttpContextAccessor(). Elsewhere, as in a background service, keep the user with the work to do and call ToUsers(user).");
            return source.ToUsers(RequestUser.Of(request)
                ?? throw new InvalidOperationException("ToCurrentUser() found no user: the IUserIdProvider of the application gives none for this web request."));
        }
    }
}
