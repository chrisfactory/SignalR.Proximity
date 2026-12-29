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
    /// <summary>Acts on the connections.</summary>
    internal sealed class ManagementHub : AboutConnectionsHub<IProximityManagement>
    {
        public ManagementHub(ConnectionRegistry connections, ProximityHubRegistry hubs) : base(connections, hubs, nameof(IProximityManagement.Disconnect)) { }

        private static readonly string SessionKey = KeyOf(nameof(IProximityManagement.DisconnectSession), typeof(string));

        protected override string MapMethod => "MapProximityManagement";

        protected override Task AnswerAsync(CutTarget target, string[]? contracts) => Connections.CutAsync(target, contracts);

        public override Task Interact(ProximityHubRequest request, object[] metaArgs)
        {
            if (request?.Argument != SessionKey)
                return base.Interact(request!, metaArgs);
            if (!Connections.HasSessions)
                throw Refuse("the hub does not know the sessions, call UseSession: MapProximityManagement(p => p.UseSession(...))");
            // Text, whatever the protocol of the connection is.
            var session = metaArgs is { Length: 1 } ? metaArgs[0]?.ToString() : null;
            if (string.IsNullOrEmpty(session))
                throw Refuse("the session is empty");
            return Connections.CutAsync(ReadTarget(request.Scope) with { Session = session }, null);
        }
    }

    /// <summary>Shows the connections.</summary>
    internal sealed class MonitoringHub : AboutConnectionsHub<IProximityMonitoring>
    {
        public MonitoringHub(ConnectionRegistry connections, ProximityHubRegistry hubs) : base(connections, hubs, nameof(IProximityMonitoring.List)) { }

        protected override string MapMethod => "MapProximityMonitoring";

        protected override Task AnswerAsync(CutTarget target, string[]? contracts) => Connections.ListAsync(target, contracts, Context.ConnectionId);
    }

    /// <summary>A hub whose connections are neither shown nor cut.</summary>
    internal interface IAboutConnectionsHub { }

    /// <summary>Does what its contract asks about the connections, instead of passing it on.</summary>
    internal abstract class AboutConnectionsHub<TContract> : ProximityHub<TContract>, IAboutConnectionsHub
    {
        private readonly ProximityHubRegistry _hubs;
        private readonly string _request;
        private readonly string _key;
        private readonly string _keyWithContracts;

        /// <param name="connections">The connections.</param>
        /// <param name="hubs">The hubs of the program.</param>
        /// <param name="request">The only method that can be asked, with or without contracts.</param>
        protected AboutConnectionsHub(ConnectionRegistry connections, ProximityHubRegistry hubs, string request)
        {
            Connections = connections;
            _hubs = hubs;
            _request = request;
            _key = KeyOf(request);
            _keyWithContracts = KeyOf(request, typeof(string[]));
        }

        protected ConnectionRegistry Connections { get; }

        protected abstract string MapMethod { get; }

        protected abstract Task AnswerAsync(CutTarget target, string[]? contracts);

        public override Task OnConnectedAsync()
        {
            // Forgetting the authorization must not let anyone see or disconnect the others.
            if (Context.Features.Get<LocalParticipant>() == null && !IsProtected(Context.GetHttpContext()?.GetEndpoint()))
                throw new HubException($"{MapMethod}() needs an authorization, such as RequireAuthorization(\"policy\"): without it, only the program of the hub can use it.");
            return base.OnConnectedAsync();
        }

        public override Task Interact(ProximityHubRequest request, object[] metaArgs)
        {
            // Joining and quitting groups is not about the contract: a client may ask it on any hub.
            if (request?.Scope?.Request?.StartsWith("Client.", StringComparison.Ordinal) == true)
                return base.Interact(request, metaArgs);
            var asked = request?.Argument;
            if (asked != _key && asked != _keyWithContracts)
                throw Refuse($"on this contract, only {_request} can be asked");
            return AnswerAsync(ReadTarget(request!.Scope), asked == _keyWithContracts ? ReadContracts(metaArgs) : null);
        }

        protected static CutTarget ReadTarget(ScopeDefinitionBase? scope) => scope?.Request switch
        {
            "Notify.All" => CutTarget.Everyone,
            "Notify.User" when scope.Argument is { } user => CutTarget.Users(new[] { user }),
            "Notify.Users" when IsList(scope.Arguments) => CutTarget.Users(scope.Arguments!),
            "Notify.Group" when scope.Argument is { } group => CutTarget.Groups(new[] { group }),
            "Notify.Groups" when IsList(scope.Arguments) => CutTarget.Groups(scope.Arguments!),
            "Notify.Client" when scope.Argument is { } client => CutTarget.Clients(new[] { client }),
            "Notify.Clients" when IsList(scope.Arguments) => CutTarget.Clients(scope.Arguments!),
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

        protected static string KeyOf(string method, params Type[] parameters) =>
            MethodDescriptor.GetMethodKey(typeof(TContract).GetMethod(method, parameters)!);

        protected static HubException Refuse(string reason) => new HubException($"Proximity request refused: {reason}.");
    }
}
