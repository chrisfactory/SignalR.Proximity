using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// Shares the cuts between the servers that share their messages: each one listens through a local connection, and cuts its own clients.
    /// </summary>
    internal sealed class ServerCuts : IHostedService, IServerCuts
    {
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

        private readonly IServiceProvider _application;
        private readonly ProximityHubRegistry _hubs;
        private readonly ConnectionRegistry _connections;
        private readonly ILogger _logger;
        private IConnection<IServerCuts>? _others;

        public ServerCuts(IServiceProvider application, ProximityHubRegistry hubs, ConnectionRegistry connections, ILogger<ServerCuts> logger)
        {
            _application = application;
            _hubs = hubs;
            _connections = connections;
            _logger = logger;
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            if (!SharesMessages())
                return;
            _hubs.Add<ServerCutsHub, IServerCuts>("proximity/server-cuts", ProximityHubOptions.Default);
            var endPoint = new ProximityEndPointBuilder();
            endPoint.Services.AddSingleton<IConnectionTransport>(new LocalTransport(_application));
            endPoint.Services.AddSingleton(new ApplicationServices(_application));
            endPoint.KeepConnected(TimeSpan.FromSeconds(5));
            _others = endPoint.Build().Value.Connect<IServerCuts>();
            _others.Client.Attach(this);
            // Before the first client, so that no cut is missed. An application whose backplane is down starts all the same, and listens once it is back.
            if (await Task.WhenAny(_others.StartAsync(CancellationToken.None), Task.Delay(Limit / 2, cancellationToken)).ConfigureAwait(false) is not Task<bool>)
                _logger.LogWarning("This server does not hear the others yet: until then, a disconnection asked on another server does not reach its clients.");
        }

        public Task StopAsync(CancellationToken cancellationToken) => _others?.StopAsync(cancellationToken) ?? Task.CompletedTask;

        /// <summary>Ends once the others are told, not once they are done.</summary>
        public async Task TellAsync(ConnectionTarget target, string[]? contracts)
        {
            if (_others == null)
                return;
            var (users, groups, connectionIds) = (target.UserNames?.ToArray(), target.GroupNames?.ToArray(), target.ConnectionIds?.ToArray());
            try
            {
                await _others.Notifier.ToOthers().NotifyAndWaitAsync(o => o.Cut(users, groups, connectionIds, contracts)).WaitAsync(Limit).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                _logger.LogError(error, "The other servers could not be told to disconnect clients.");
                throw new HubException("The clients of this server are disconnected, but the other servers could not be told.");
            }
        }

        void IServerCuts.Cut(string[]? users, string[]? groups, string[]? connectionIds, string[]? contracts) =>
            _ = _connections.CutAsync(ConnectionTarget.Of(users, groups, connectionIds), contracts);

        private bool SharesMessages()
        {
            var manager = _application.GetService<HubLifetimeManager<ServerCutsHub>>();
            // Azure SignalR Service only knows the hubs that are mapped, and this one must not be.
            return manager is not (null or DefaultHubLifetimeManager<ServerCutsHub>)
                && manager.GetType().Namespace?.StartsWith("Microsoft.Azure.SignalR", StringComparison.Ordinal) != true;
        }
    }
}
