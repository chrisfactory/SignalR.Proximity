using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using System;

namespace SignalR.Proximity
{
    internal class ClientBuilder<TContract> : IClientBuilder<TContract>
    {
        public ClientBuilder(HubConnection cnx, JoinedGroups groups, ArgumentFormat format, SendQueue queue)
        {
            Services = new ServiceCollection();
            Services.AddSingleton(cnx);
            Services.AddSingleton(groups);
            Services.AddSingleton(format);
            Services.AddSingleton(queue);
        }
        public IServiceCollection Services { get; }

        public Lazy<IClient<TContract>> Build()
        {
            var services = this.Services.Copy();
            services.AddSingleton<IContractDescriptor<TContract>, ContractDescriptor<TContract>>();
            services.AddSingleton<IContractDescriptor>(p => p.GetRequiredService<IContractDescriptor<TContract>>());
            services.AddTransient<IClient<TContract>, Client<TContract>>();
            return new Lazy<IClient<TContract>>(() => services.BuildServiceProvider().GetRequiredService<IClient<TContract>>());
        }
    }
}
