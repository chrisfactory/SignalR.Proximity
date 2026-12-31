using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// The hubs mapped in this program.
    /// </summary>
    internal sealed class ProximityHubRegistry
    {
        private readonly List<MappedHub> _hubs = new List<MappedHub>();

        public void Add<TProximityHub, TContract>(string pattern, ProximityHubOptions options)
            where TProximityHub : ProximityHub<TContract>
        {
            lock (_hubs)
            {
                if (options.Session != null && _hubs.Exists(h => h.Options.Session != null))
                    throw new InvalidOperationException("Several MapProximityManagement() tell how to read the session: only one may, for all the contracts.");
                _hubs.Add(new MappedHub(typeof(TProximityHub), typeof(TContract), pattern, options, CreateHandler<TProximityHub>));
            }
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

        /// <summary>Gives the session of a connection. Null when the application does not tell it.</summary>
        public Func<HubCallerContext, string?>? ReadSession
        {
            get
            {
                lock (_hubs)
                    return _hubs.Find(h => h.Options.Session != null)?.Options.Session;
            }
        }

        /// <summary>The contracts whose connections can be cut.</summary>
        public HashSet<string> GetContracts()
        {
            lock (_hubs)
                return _hubs.Where(h => !typeof(IAboutConnectionsHub).IsAssignableFrom(h.Hub)).Select(h => ContractName.Of(h.Contract)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        private static ConnectionHandler CreateHandler<THub>(IServiceProvider services) where THub : Hub
        {
            var application = services.GetRequiredService<IHubProtocolResolver>();
            // A backplane only sends the bytes of the protocols of the application: local connections then do without the sender.
            var withSender = services.GetRequiredService<HubLifetimeManager<THub>>() is DefaultHubLifetimeManager<THub>;
            // The lifetime manager is the one of remote connections, hence the same groups and the same clients.
            return ActivatorUtilities.CreateInstance<HubConnectionHandler<THub>>(services, new LocalProtocol.Resolver(application, withSender),
                OptionsWithoutLimit<HubOptions>(services), OptionsWithoutLimit<HubOptions<THub>>(services));
        }

        /// <summary>The options of the application, without the largest message: it protects from remote clients, and would cut a connection that is never cut.</summary>
        private static IOptions<TOptions> OptionsWithoutLimit<TOptions>(IServiceProvider services) where TOptions : HubOptions, new() =>
            Options.Create(new OptionsFactory<TOptions>(
                services.GetServices<IConfigureOptions<TOptions>>(),
                services.GetServices<IPostConfigureOptions<TOptions>>().Append(new PostConfigureOptions<TOptions>(null, o => o.MaximumReceiveMessageSize = null)),
                services.GetServices<IValidateOptions<TOptions>>()).Create(Options.DefaultName));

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

    internal sealed record MappedHub(Type Hub, Type Contract, string Pattern, ProximityHubOptions Options, Func<IServiceProvider, ConnectionHandler> CreateHandler)
    {
        private ConnectionHandler? _handler;

        public ConnectionHandler GetHandler(IServiceProvider application) =>
            LazyInitializer.EnsureInitialized(ref _handler, () => CreateHandler(application));
    }
}
