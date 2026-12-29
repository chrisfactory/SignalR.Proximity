using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Linq;

namespace SignalR.Proximity
{
    internal class ConnectionBuilder<TContract> : IConnectionBuilder<TContract>
    {
        public ConnectionBuilder(IHubConnectionBuilder build, IServiceCollection services)
        {
            Services = services.Copy();
            Services.AddSingleton<IContractDescriptor<TContract>, ContractDescriptor<TContract>>();
            Services.AddSingleton<IContractDescriptor>(p => p.GetRequiredService<IContractDescriptor<TContract>>());

            Services.AddSingleton<ArgumentFormat>();
            Services.AddSingleton<Retries>();
            Services.AddSingleton<HubConnectionBuilderConfigure<TContract>>();
            Services.AddSingleton(p => p.GetRequiredService<HubConnectionBuilderConfigure<TContract>>().Configure(build));
            Services.AddSingleton(p => p.GetRequiredService<IHubConnectionBuilder>().Build());

            Services.AddSingleton(p => new SendQueue(typeof(TContract), p.GetService<ApplicationServices>()?.Provider.GetService<ILogger<INotifier<TContract>>>()));
            Services.AddSingleton<JoinedGroups>();
            Services.AddSingleton<ConnectionStatus>();
            Services.AddSingleton<Connector>();
            Services.AddSingleton<IClientBuilder<TContract>, ClientBuilder<TContract>>();
            Services.AddSingleton(p => p.GetRequiredService<IClientBuilder<TContract>>().Build());
            Services.AddSingleton<INotifierBuilder<TContract>, NotifierBuilder<TContract>>();
            Services.AddSingleton(p => p.GetRequiredService<INotifierBuilder<TContract>>().Build());

            Services.AddSingleton<IConnection<TContract>, Connection<TContract>>();
        }
        public IServiceCollection Services { get; }

        public IConnection<TContract> Build()
        {
            return Services.BuildServiceProvider().GetRequiredService<IConnection<TContract>>();
        }
    }


    internal class HubConnectionBuilderConfigure<TContract>
    {
        private readonly ProximityEndPointConfig _config;
        private readonly Retries _retries;
        private readonly IPatternProvider _urlProvider;
        private readonly Action<HttpConnectionOptions> _configureHttpConnection;
        private readonly Action<IHubConnectionBuilder>? _customConfigHub;
        private readonly IConnectionTransport? _transport;
        private readonly ArgumentFormat _format;
        public HubConnectionBuilderConfigure(
            IServiceProvider serviceProvider,
            IOptions<ProximityEndPointConfig> configOptions,
            Retries retries,
            IPatternProvider urlProvider,
            Action<HttpConnectionOptions> configureHttpConnection,
            ArgumentFormat format)
        {
            _format = format;
            _customConfigHub = serviceProvider.GetService<Action<IHubConnectionBuilder>>();
            _transport = serviceProvider.GetService<IConnectionTransport>();
            _config = configOptions.Value;
            _retries = retries;
            _urlProvider = urlProvider;
            _configureHttpConnection = configureHttpConnection;
        }

        public IHubConnectionBuilder Configure(IHubConnectionBuilder builder)
        {
            var pattern = _urlProvider.GetPattern();
            builder.WithAutomaticReconnect(_retries);
            if (_transport == null)
                builder.WithUrl(GetHubUrl(_config.UrlBase, pattern), _configureHttpConnection);
            _customConfigHub?.Invoke(builder);
            ChooseFormat(builder);
            builder.Services.PostConfigure<HttpConnectionOptions>(o =>
            {
                if (o.AccessTokenProvider is { } getToken)
                    o.AccessTokenProvider = _retries.Watch(getToken);
            });
            _transport?.Configure<TContract>(builder, pattern, _configureHttpConnection); // last: it has the final say

            return builder;
        }

        private void ChooseFormat(IHubConnectionBuilder builder)
        {
            if (builder.Services.LastOrDefault(s => s.ServiceType == typeof(IHubProtocol))?.ImplementationType == typeof(JsonHubProtocol))
                return;
            using var services = builder.Services.BuildServiceProvider();
            var protocol = services.GetService<IHubProtocol>();
            if (protocol is null or JsonHubProtocol)
                return;
            // Another library for the same JSON, such as Newtonsoft: contracts have their own form, which only the default one copies untouched.
            if (protocol.Name == "json")
                builder.Services.AddSingleton<IHubProtocol, JsonHubProtocol>();
            else
                _format.UseProtocol(protocol);
        }

        public virtual Uri GetHubUrl(Uri? UrlBase, string pattern)
        {
            return UrlBase != null ? new Uri(UrlBase, pattern) : new Uri(pattern, UriKind.Relative);
        }
    }

}
