using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using SignalR.Proximity.Hosting;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    /// <summary>
    /// Runs the requests received from clients. Everything in a request comes from the client:
    /// whatever is wrong with it is reported to that client as a <see cref="HubException"/>.
    /// </summary>
    internal static class HubExtensions
    {
        internal static async Task ResolveInteractAsync(this Hub hub, ProximityHubRequest? request, object?[]? data,
            IReadOnlyDictionary<string, MethodInfo> methods, ProximityHubOptions options)
        {
            var scope = request?.Scope ?? throw Refuse("the request has no scope");
            var name = scope.Request;
            // A participant of this very program is trusted.
            var isLocal = hub.Context.Features.Get<LocalParticipant>() != null;

            if (name != null && name.StartsWith("Client.", StringComparison.Ordinal))
            {
                await ResolveInteractClientAsync(hub, scope, options, isLocal);
                return;
            }

            var proxy = ResolveInteractWithClientsProxy(hub, scope);
            if (string.IsNullOrWhiteSpace(request.Argument))
                throw Refuse("the request has no method");
            if (!isLocal && options.NotifyPolicy?.Invoke(hub.Context) == false)
                throw Refuse("clients only receive on this contract");
            if (!methods.TryGetValue(request.Argument, out var method))
                throw Refuse($"the contract has no method '{request.Argument}'");
            data ??= Array.Empty<object?>();
            if (data.Length != method.GetParameters().Length)
                throw Refuse($"'{request.Argument}' does not take {data.Length} argument(s)");
            LocalProtocol.SendAs(hub.Context);
            await proxy.SendCoreAsync(request.Argument, data);
        }

        private static IClientProxy ResolveInteractWithClientsProxy(Hub hub, ScopeDefinitionBase scope) => scope.Request switch
        {
            NotifierScopeDefinition.TargetAll => hub.Clients.All,
            NotifierScopeDefinition.TargetAllExcept => hub.Clients.AllExcept(Arguments(scope)),
            NotifierScopeDefinition.TargetGroup => hub.Clients.Group(Argument(scope)),
            NotifierScopeDefinition.TargetGroups => hub.Clients.Groups(Arguments(scope)),
            NotifierScopeDefinition.TargetGroupExcept => hub.Clients.GroupExcept(Argument(scope), Arguments(scope)),
            NotifierScopeDefinition.TargetClient => hub.Clients.Client(Argument(scope)),
            NotifierScopeDefinition.TargetClients => hub.Clients.Clients(Arguments(scope)),
            NotifierScopeDefinition.TargetUser => hub.Clients.User(Argument(scope)),
            NotifierScopeDefinition.TargetUsers => hub.Clients.Users(Arguments(scope)),
            NotifierScopeDefinition.TargetOthers => hub.Clients.Others,
            NotifierScopeDefinition.TargetOthersInGroup => hub.Clients.OthersInGroup(Argument(scope)),
            _ => throw UnknownScope(scope),
        };

        private static async Task ResolveInteractClientAsync(Hub hub, ScopeDefinitionBase scope, ProximityHubOptions options, bool isLocal)
        {
            var connections = (hub as IProximityHub)?.Services?.GetService<ConnectionRegistry>();
            switch (scope.Request)
            {
                case ClientScopeDefinition.ClientJoinGroups:
                    // All or nothing: a refusal must not leave the client in part of the groups.
                    var lastCut = connections?.LastCut ?? 0;
                    if (!isLocal && options.GroupPolicy != null)
                        foreach (var group in Arguments(scope))
                            if (!await options.GroupPolicy(new ProximityGroupRequest(group, hub.Context)))
                                throw Refuse($"the group '{group}' is not allowed");
                    foreach (var group in Arguments(scope))
                    {
                        // Before joining: whoever cuts the group from now on finds this client.
                        if (connections != null)
                            await connections.JoiningAsync(hub.Context.ConnectionId, group, lastCut);
                        await hub.Groups.AddToGroupAsync(hub.Context.ConnectionId, group);
                    }
                    break;
                case ClientScopeDefinition.ClientQuitGroups:
                    foreach (var group in Arguments(scope))
                    {
                        await hub.Groups.RemoveFromGroupAsync(hub.Context.ConnectionId, group);
                        connections?.Quitted(hub.Context.ConnectionId, group);
                    }
                    break;
                default:
                    throw UnknownScope(scope);
            }
        }

        private static string Argument(ScopeDefinitionBase scope) =>
            scope.Argument ?? throw Refuse($"the scope '{scope.Request}' needs an 'Argument'");

        private static IReadOnlyList<string> Arguments(ScopeDefinitionBase scope)
        {
            var arguments = scope.Arguments ?? throw Refuse($"the scope '{scope.Request}' needs 'Arguments'");
            foreach (var argument in arguments)
                if (argument == null)
                    throw Refuse($"the scope '{scope.Request}' has an empty item in 'Arguments'");
            return arguments;
        }

        private static HubException UnknownScope(ScopeDefinitionBase scope) => Refuse($"unknown scope '{scope.Request}'");

        internal static HubException Refuse(string reason) => new HubException($"Proximity request refused: {reason}.");
    }
}
