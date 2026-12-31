using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>Does what its contract asks about the connections, instead of passing it on.</summary>
    internal abstract class AboutConnectionsHub<TContract> : ProximityHub<TContract>, IAboutConnectionsHub
    {
        private readonly string _request;
        private readonly string _key;
        private readonly string _keyWithContracts;

        /// <param name="connections">The connections.</param>
        /// <param name="hubs">The hubs of the program.</param>
        /// <param name="request">The only method that can be asked, with or without contracts.</param>
        protected AboutConnectionsHub(ConnectionRegistry connections, ProximityHubRegistry hubs, string request)
        {
            Connections = connections;
            Hubs = hubs;
            _request = request;
            _key = KeyOf(request);
            _keyWithContracts = KeyOf(request, typeof(string[]));
        }

        protected ConnectionRegistry Connections { get; }

        protected ProximityHubRegistry Hubs { get; }

        protected abstract string MapMethod { get; }

        protected abstract Task AnswerAsync(ConnectionTarget target, string[]? contracts);

        public override Task OnConnectedAsync()
        {
            // Forgetting the authorization must not let anyone see or disconnect the others.
            if (Context.Features.Get<LocalParticipant>() == null && !IsProtected(Context.GetHttpContext()?.GetEndpoint()))
                throw new HubException($"{MapMethod}() needs an authorization, such as RequireAuthorization(\"policy\"): without it, only the program of the hub can use it.");
            return base.OnConnectedAsync();
        }

        public sealed override Task Interact(ProximityHubRequest request, object[] metaArgs)
        {
            // Joining and quitting groups is not about the contract: a client may ask it on any hub.
            if (request?.Scope?.Request?.StartsWith("Client.", StringComparison.Ordinal) == true)
                return base.Interact(request, metaArgs);
            if (Context.Features.Get<LocalParticipant>() == null && Options.NotifyPolicy?.Invoke(Context) == false)
                throw Refuse("ReceiveOnly does not let this client ask anything");
            return AskAsync(request ?? new ProximityHubRequest(), metaArgs);
        }

        protected virtual Task AskAsync(ProximityHubRequest request, object[] metaArgs)
        {
            var asked = request.Argument;
            if (asked != _key && asked != _keyWithContracts)
                throw Refuse($"on this contract, only {_request} can be asked");
            return AnswerAsync(ReadTarget(request.Scope), asked == _keyWithContracts ? ReadContracts(metaArgs) : null);
        }

        protected static ConnectionTarget ReadTarget(ScopeDefinitionBase? scope) => scope?.Request switch
        {
            NotifierScopeDefinition.TargetAll => ConnectionTarget.Everyone,
            NotifierScopeDefinition.TargetUser when scope.Argument is { } user => ConnectionTarget.Users(new[] { user }),
            NotifierScopeDefinition.TargetUsers when IsList(scope.Arguments) => ConnectionTarget.Users(scope.Arguments!),
            NotifierScopeDefinition.TargetGroup when scope.Argument is { } group => ConnectionTarget.Groups(new[] { group }),
            NotifierScopeDefinition.TargetGroups when IsList(scope.Arguments) => ConnectionTarget.Groups(scope.Arguments!),
            NotifierScopeDefinition.TargetClient when scope.Argument is { } client => ConnectionTarget.Clients(new[] { client }),
            NotifierScopeDefinition.TargetClients when IsList(scope.Arguments) => ConnectionTarget.Clients(scope.Arguments!),
            _ => throw Refuse("this contract targets users, groups, clients or everyone"),
        };

        private static bool IsList(IReadOnlyList<string>? items) => items != null && items.All(i => i != null);

        private string[] ReadContracts(object?[]? arguments)
        {
            // The argument comes as the protocol of the connection reads it: System.Text.Json, MessagePack or Newtonsoft.Json.
            var names = (arguments is { Length: 1 } ? arguments[0] : null) switch
            {
                JsonElement { ValueKind: JsonValueKind.Array } json => json.EnumerateArray().Select(n => n.ToString()).ToArray(),
                IEnumerable<object?> list => list.Select(n => n?.ToString() ?? "").ToArray(),
                _ => Array.Empty<string>(),
            };
            // An empty list is rather a mistake than a wish to cut everything.
            if (names.Length == 0)
                throw Refuse("the list of contracts is empty");
            var known = Hubs.GetContracts();
            foreach (var name in names)
                if (!known.Contains(name))
                    throw Refuse($"no hub of this program serves the contract '{name}'");
            return names;
        }

        private static bool IsProtected(Endpoint? endpoint) =>
            endpoint != null
            && endpoint.Metadata.GetMetadata<IAllowAnonymous>() == null
            && (endpoint.Metadata.GetMetadata<IAuthorizeData>() != null || endpoint.Metadata.GetMetadata<AuthorizationPolicy>() != null);

        protected static string KeyOf(string method, params Type[] parameters) =>
            MethodDescriptor.GetMethodKey(typeof(TContract).GetMethod(method, parameters)!);

        protected static HubException Refuse(string reason) => HubExtensions.Refuse(reason);
    }
}
