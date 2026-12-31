using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SignalR.Proximity.Core;
using System;

namespace SignalR.Proximity.Hosting
{
    internal class ProximityHubBuilder<TProximityHub, TContract> : IProximityHubBuilder<TProximityHub, TContract>
         where TProximityHub : ProximityHub<TContract>
    {
        private readonly ProximityHubRegistry _registry;
        private readonly int? _maxConnectionsPerUser;

        public ProximityHubBuilder(ProximityHubRegistry registry, IOptions<ProximityHostingOptions> application)
        {
            _registry = registry;
            _maxConnectionsPerUser = application.Value.MaxConnectionsPerUser;
            if (_maxConnectionsPerUser < 1)
                throw new InvalidOperationException("MaxConnectionsPerUser must be at least 1, or null for no limit.");
            Services = new ServiceCollection();
            Services.AddOptions<ProximityConfigurationCore>(); 
            Services.AddSingleton<IContractDescriptor<TContract>, ContractDescriptor<TContract>>();
            Services.AddSingleton<IContractDescriptor>(p => p.GetRequiredService<IContractDescriptor<TContract>>());
            Services.AddSingleton<IPatternProvider, ContractPatternProvider>();
        }

        public IServiceCollection Services { get; }

        public HubEndpointConventionBuilder Build()
        {
            var provider = this.Services.BuildServiceProvider();
            var httpOptions = provider.GetServices<Action<HttpConnectionDispatcherOptions>>();
            var endPointBuilder = provider.GetRequiredService<IEndpointRouteBuilder>();
            var patternProvider = provider.GetRequiredService<IPatternProvider>();
            var pattern = patternProvider.GetPattern();
            var options = provider.GetRequiredService<IOptions<ProximityHubOptions>>().Value;
            options.Contract = ContractName.Of(typeof(TContract));
            options.MaxConnectionsPerUser = _maxConnectionsPerUser;
            _registry.Add<TProximityHub, TContract>(pattern, options);
            var endpoint = endPointBuilder.MapHub<TProximityHub>(pattern, o =>
            {
                foreach (var configure in httpOptions)
                    configure(o);
            }).WithMetadata(options);
            endpoint.Add(EndpointGuard.Guard);
            return endpoint;
        }
    }
}
