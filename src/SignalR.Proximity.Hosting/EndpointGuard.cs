using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Matching;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>Refuses the foreign origins, the expired sessions and the connections in excess, on every request of a contract: the negotiation as well as each transport.</summary>
    /// <remarks>
    /// In two places, which may both apply. On the endpoint itself: something else than the routing may choose it. And while routing, after every other policy:
    /// Azure SignalR replaces the endpoint of the negotiation, and what was added to that endpoint is lost without a word.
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
            endpoint.Metadata.GetMetadata<ProximityHubOptions>() is { NeedsGuard: true } options ? options : null;

        /// <summary>Guards the endpoint itself.</summary>
        public static void Guard(EndpointBuilder endpoint)
        {
            if (endpoint.Metadata.OfType<ProximityHubOptions>().LastOrDefault() is { NeedsGuard: true } options)
                endpoint.RequestDelegate = Guard(endpoint.RequestDelegate, options, endpoint.DisplayName);
        }

        // The metadata stay: the authorization and CORS apply first, as without the guard.
        private static Endpoint Guard(Endpoint endpoint)
        {
            var guarded = Guard(endpoint.RequestDelegate, Find(endpoint)!, endpoint.DisplayName);
            return endpoint is RouteEndpoint route
                ? new RouteEndpoint(guarded, route.RoutePattern, route.Order, route.Metadata, route.DisplayName)
                : new Endpoint(guarded, endpoint.Metadata, endpoint.DisplayName);
        }

        private static RequestDelegate Guard(RequestDelegate? next, ProximityHubOptions options, string? name)
        {
            if (next == null)
                throw new InvalidOperationException($"{name} has nothing to guard.");
            return async context =>
            {
                if (options.Origins?.Accepts(context.Request) == false)
                {
                    await RefuseAsync(context, StatusCodes.Status403Forbidden, "This origin is not in AllowOrigins.");
                    return;
                }
                if (options.RefusesExpiredSessions && IsExpired(context))
                {
                    if (await NeedsUserAsync(context))
                    {
                        await RefuseAsync(context, StatusCodes.Status401Unauthorized, "The session has expired.");
                        return;
                    }
                    // Anybody may come: this one comes as anybody.
                    context.User = new ClaimsPrincipal(new ClaimsIdentity());
                    context.Features.Set<IAuthenticateResultFeature>(null);
                }
                if (options.LimitsConnections && RequestUser.Of(context) is { Length: > 0 } user)
                    await LimitAsync(context, user, options, next);
                else
                    await next(context);
            };
        }

        private static async Task LimitAsync(HttpContext context, string user, ProximityHubOptions options, RequestDelegate next)
        {
            var limits = context.RequestServices.GetRequiredService<ConnectionLimits>();
            // A WebSocket over HTTP/2 is a CONNECT.
            var isTransport = HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsConnect(context.Request.Method);
            var isNegotiation = HttpMethods.IsPost(context.Request.Method) && context.Request.Path.Value?.TrimEnd('/').EndsWith("/negotiate", StringComparison.OrdinalIgnoreCase) == true;
            // The place is taken before the hub opens: a client that never does counts too.
            using var place = isTransport ? limits.Enter(user, context, options) : null;
            if (isTransport ? place == null : isNegotiation && !limits.HasRoom(user, options))
                await RefuseAsync(context, StatusCodes.Status429TooManyRequests, "This user has too many connections.");
            else
                await next(context);
        }

        private static async Task<bool> NeedsUserAsync(HttpContext context)
        {
            var metadata = context.GetEndpoint()?.Metadata;
            if (metadata?.GetMetadata<IAllowAnonymous>() != null)
                return false;
            return metadata == null || metadata.GetMetadata<IAuthorizeData>() != null || metadata.GetMetadata<AuthorizationPolicy>() != null
                || (context.RequestServices.GetService<IAuthorizationPolicyProvider>() is { } policies && await policies.GetFallbackPolicyAsync() != null);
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
