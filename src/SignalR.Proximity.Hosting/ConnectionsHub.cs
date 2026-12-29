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
    /// <summary>Does what <see cref="IProximityConnections"/> asks, instead of passing it on.</summary>
    internal sealed class ConnectionsHub : ProximityHub<IProximityConnections>
    {
        private static readonly string DisconnectKey = KeyOf(nameof(IProximityConnections.Disconnect));
        private static readonly string DisconnectContractsKey = KeyOf(nameof(IProximityConnections.Disconnect), typeof(string[]));
        private static readonly string DisconnectedKey = KeyOf(nameof(IProximityConnections.Disconnected), typeof(ProximityConnectionInfo[]));
        private static readonly string ListKey = KeyOf(nameof(IProximityConnections.List));
        private static readonly string ListContractsKey = KeyOf(nameof(IProximityConnections.List), typeof(string[]));
        private static readonly string ListedKey = KeyOf(nameof(IProximityConnections.Listed), typeof(ProximityConnectionInfo[]));

        private readonly ConnectionRegistry _connections;
        private readonly ProximityHubRegistry _hubs;

        public ConnectionsHub(ConnectionRegistry connections, ProximityHubRegistry hubs)
        {
            _connections = connections;
            _hubs = hubs;
        }

        public override Task OnConnectedAsync()
        {
            // Forgetting the authorization must not let anyone disconnect the others.
            if (Context.Features.Get<LocalParticipant>() == null && !IsProtected(Context.GetHttpContext()?.GetEndpoint()))
                throw new HubException("MapProximityConnections() needs an authorization, such as RequireAuthorization(\"policy\"): without it, only the program of the hub can use it.");
            return base.OnConnectedAsync();
        }

        public override async Task Interact(ProximityHubRequest request, object[] metaArgs)
        {
            var asked = request?.Argument;
            var isList = asked == ListKey || asked == ListContractsKey;
            if (!isList && asked != DisconnectKey && asked != DisconnectContractsKey)
                throw Refuse("on this contract, only Disconnect and List can be asked");
            var target = ReadTarget(request!.Scope);
            var contracts = asked == DisconnectContractsKey || asked == ListContractsKey ? ReadContracts(metaArgs) : null;
            var connections = isList ? _connections.List(target, contracts) : await _connections.CutAsync(target, contracts);
            LocalProtocol.SendAs(Context);
            await (isList ? Clients.Caller : Clients.All).SendCoreAsync(isList ? ListedKey : DisconnectedKey, new object[] { connections });
        }

        private static CutTarget ReadTarget(ScopeDefinitionBase? scope) => scope?.Request switch
        {
            "Notify.All" => CutTarget.Everyone,
            "Notify.User" when scope.Argument is { } user => CutTarget.Users(new[] { user }),
            "Notify.Users" when IsList(scope.Arguments) => CutTarget.Users(scope.Arguments!),
            "Notify.Group" when scope.Argument is { } group => CutTarget.Groups(new[] { group }),
            "Notify.Groups" when IsList(scope.Arguments) => CutTarget.Groups(scope.Arguments!),
            _ => throw Refuse("this contract targets users, groups or everyone"),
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
            var known = _hubs.GetContracts();
            foreach (var name in names)
                if (!known.Contains(name))
                    throw Refuse($"no hub of this program serves the contract '{name}'");
            return names;
        }

        private static bool IsProtected(Endpoint? endpoint) =>
            endpoint != null
            && endpoint.Metadata.GetMetadata<IAllowAnonymous>() == null
            && (endpoint.Metadata.GetMetadata<IAuthorizeData>() != null || endpoint.Metadata.GetMetadata<AuthorizationPolicy>() != null);

        private static string KeyOf(string method, params Type[] parameters) =>
            MethodDescriptor.GetMethodKey(typeof(IProximityConnections).GetMethod(method, parameters)!);

        private static HubException Refuse(string reason) => new HubException($"Proximity request refused: {reason}.");
    }
}
