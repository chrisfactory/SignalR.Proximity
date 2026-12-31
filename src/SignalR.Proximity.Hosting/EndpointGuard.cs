using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Matching;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>Refuses the foreign origins and the expired sessions, on every request of a contract: the negotiation as well as each transport.</summary>
    /// <remarks>
    /// While routing, and after every other policy: Azure SignalR replaces the endpoint of the negotiation, and what was added to that endpoint would be lost without a word.
    /// </remarks>
    internal sealed class EndpointGuard : MatcherPolicy, IEndpointSelectorPolicy
    {
        private readonly ConditionalWeakTable<Endpoint, Endpoint> _guarded = new ConditionalWeakTable<Endpoint, Endpoint>();

        public override int Order => int.MaxValue;

        public bool AppliesToEndpoints(IReadOnlyList<Endpoint> endpoints) => endpoints.Any(e => Find(e) != null);

        public Task ApplyAsync(HttpContext httpContext, CandidateSet candidates)
        {
            for (var i = 0; i < candidates.Count; i++)
                if (candidates.IsValidCandidate(i) && candidates[i].Endpoint is { } endpoint && Find(endpoint) != null)
                    candidates.ReplaceEndpoint(i, _guarded.GetValue(endpoint, Guard), candidates[i].Values);
            return Task.CompletedTask;
        }

        private static ProximityHubOptions? Find(Endpoint endpoint) =>
            endpoint.Metadata.GetMetadata<ProximityHubOptions>() is { } options && (options.Origins != null || options.RefusesExpiredSessions) ? options : null;

        // The metadata stay: the authorization and CORS apply first, as without the guard.
        private static Endpoint Guard(Endpoint endpoint)
        {
            var options = Find(endpoint)!;
            var next = endpoint.RequestDelegate ?? throw new InvalidOperationException($"{endpoint.DisplayName} has nothing to guard.");
            RequestDelegate guarded = context =>
            {
                if (options.Origins?.Accepts(context.Request) == false)
                    return RefuseAsync(context, StatusCodes.Status403Forbidden, "This origin is not in AllowOrigins.");
                if (options.RefusesExpiredSessions && IsExpired(context))
                    return RefuseAsync(context, StatusCodes.Status401Unauthorized, "The session has expired.");
                return next(context);
            };
            return endpoint is RouteEndpoint route
                ? new RouteEndpoint(guarded, route.RoutePattern, route.Order, route.Metadata, route.DisplayName)
                : new Endpoint(guarded, endpoint.Metadata, endpoint.DisplayName);
        }

        // JwtBearer accepts a token for five more minutes: the connection would be closed at once, and the client would come back again and again.
        private static bool IsExpired(HttpContext context) =>
            context.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult?.Properties?.ExpiresUtc <= DateTimeOffset.UtcNow;

        private static Task RefuseAsync(HttpContext context, int statusCode, string reason)
        {
            context.Response.StatusCode = statusCode;
            return context.Response.WriteAsync(reason);
        }
    }
}
