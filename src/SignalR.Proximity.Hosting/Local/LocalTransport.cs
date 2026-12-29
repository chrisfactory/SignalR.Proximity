using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// Links the usual client to the usual hub through memory. Everything above the transport is shared with remote connections:
    /// identifiers, groups, scopes, JSON, order and errors are the same because the code is the same.
    /// </summary>
    internal sealed class LocalTransport : IConnectionTransport
    {
        private readonly IServiceProvider _application;

        public LocalTransport(IServiceProvider application) => _application = application;

        public void Configure<TContract>(IHubConnectionBuilder builder, string pattern, Action<HttpConnectionOptions> configureHttpConnection)
        {
            // Only the headers have a meaning here: an IUserIdProvider may read them.
            var http = new HttpConnectionOptions();
            configureHttpConnection(http);
            // Reconnecting has no meaning once the application stops.
            var retryPolicy = (IRetryPolicy?)builder.Services.LastOrDefault(s => s.ServiceType == typeof(IRetryPolicy))?.ImplementationInstance;
            if (retryPolicy != null && _application.GetService<IHostApplicationLifetime>() is { } lifetime)
                builder.Services.AddSingleton<IRetryPolicy>(new UntilStopping(retryPolicy, lifetime.ApplicationStopping));
            var protocol = builder.Services.Last(s => s.ServiceType == typeof(IHubProtocol)); // the builder always has one
            builder.Services.AddSingleton<IHubProtocol>(p => new LocalProtocol(Create(protocol, p), isHub: false));
            // The errors of the subscribers go to the logs of the application.
            if (_application.GetService<ILoggerFactory>() is { } logs)
                builder.Services.AddSingleton(logs);
            builder.Services.AddSingleton<EndPoint>(new LocalEndPoint(pattern));
            builder.Services.AddSingleton<IConnectionFactory>(new Factory(_application, typeof(TContract), pattern, http.Headers));
        }

        private static IHubProtocol Create(ServiceDescriptor protocol, IServiceProvider services) => (IHubProtocol)(
            protocol.ImplementationInstance
            ?? protocol.ImplementationFactory?.Invoke(services)
            ?? ActivatorUtilities.CreateInstance(services, protocol.ImplementationType!));

        private sealed class UntilStopping : IRetryPolicy
        {
            private readonly IRetryPolicy _policy;
            private readonly CancellationToken _stopping;

            public UntilStopping(IRetryPolicy policy, CancellationToken stopping)
            {
                _policy = policy;
                _stopping = stopping;
            }

            public TimeSpan? NextRetryDelay(RetryContext retryContext) => _stopping.IsCancellationRequested ? null : _policy.NextRetryDelay(retryContext);
        }

        private sealed class LocalEndPoint : EndPoint
        {
            private readonly string _pattern;

            public LocalEndPoint(string pattern) => _pattern = pattern;

            public override string ToString() => "local:" + _pattern;
        }

        private sealed class Factory : IConnectionFactory
        {
            private readonly IServiceProvider _application;
            private readonly Type _contract;
            private readonly string _pattern;
            private readonly IDictionary<string, string> _headers;

            public Factory(IServiceProvider application, Type contract, string pattern, IDictionary<string, string> headers)
            {
                _application = application;
                _contract = contract;
                _pattern = pattern;
                _headers = headers;
            }

            public ValueTask<ConnectionContext> ConnectAsync(EndPoint endpoint, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var registry = _application.GetService<ProximityHubRegistry>()
                    ?? throw new HubNotMappedException("The local end point needs the services of the hub: add services.AddSignalR() and services.AddProximity(), without argument, from SignalR.Proximity.Hosting.");
                var hub = registry.Find(_contract, _pattern);
                var stopping = _application.GetService<IHostApplicationLifetime>()?.ApplicationStopping ?? CancellationToken.None;
                if (stopping.IsCancellationRequested)
                    throw new HubNotMappedException("The application is stopping.");
                return new ValueTask<ConnectionContext>(LocalConnection.Open(_application, hub, _headers));
            }
        }
    }
}
