using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// The hubs mapped in this program, for the local end point.
    /// </summary>
    internal sealed class ProximityHubRegistry
    {
        private readonly List<MappedHub> _hubs = new List<MappedHub>();

        public void Add<TProximityHub, TContract>(string pattern, ProximityHubOptions options)
            where TProximityHub : ProximityHub<TContract>
        {
            lock (_hubs)
                _hubs.Add(new MappedHub(typeof(TProximityHub), typeof(TContract), pattern, options, services => services.GetRequiredService<HubConnectionHandler<TProximityHub>>()));
        }

        /// <summary>
        /// The rules of a hub, from its type only. When it is mapped with different rules, those that refuse everything.
        /// </summary>
        public ProximityHubOptions? FindOptions(Type hub)
        {
            ProximityHubOptions[] options;
            lock (_hubs)
                options = _hubs.Where(h => h.Hub == hub).Select(h => h.Options).ToArray();
            return options.Length < 2 || options.All(o => o.NotifyPolicy == null && o.GroupPolicy == null)
                ? options.FirstOrDefault()
                : ProximityHubOptions.Closed;
        }

        /// <summary>
        /// Finds the only hub of the contract or, when there are several, the one a remote client would reach.
        /// </summary>
        public MappedHub Find(Type contract, string pattern)
        {
            MappedHub[] hubs;
            lock (_hubs)
                hubs = _hubs.Where(h => h.Contract == contract).ToArray();
            if (hubs.Length == 0)
                throw new HubNotMappedException($"No hub of this program serves '{contract}': call MapProximity<{contract.Name}>() before starting the connection.");
            if (hubs.Length == 1)
                return hubs[0];
            return hubs.FirstOrDefault(h => string.Equals(h.Pattern, pattern, StringComparison.OrdinalIgnoreCase))
                ?? throw new HubNotMappedException($"Several hubs of this program serve '{contract}', none at '{pattern}': give the local end point the pattern of one of them ({string.Join(", ", hubs.Select(h => h.Pattern))}).");
        }
    }

    internal sealed record MappedHub(Type Hub, Type Contract, string Pattern, ProximityHubOptions Options, Func<IServiceProvider, ConnectionHandler> GetHandler);
}
