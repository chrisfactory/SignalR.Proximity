using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using System;

namespace SignalR.Proximity
{
    internal class NotifierBuilder<TContract> : INotifierBuilder<TContract>
    {
        public NotifierBuilder(HubConnection cnx, SendQueue queue, LatestCalls latest, ArgumentFormat format)
        {
            Services = new ServiceCollection();
            Services.AddSingleton(cnx);
            Services.AddSingleton(queue);
            Services.AddSingleton(latest);
            Services.AddSingleton(format);
        }
        public IServiceCollection Services { get; }

        public Lazy<INotifier<TContract>> Build()
        {
            var services = this.Services.Copy();
            services.AddTransient<INotifier<TContract>, Notifier<TContract>>();
            return new Lazy<INotifier<TContract>>(() => services.BuildServiceProvider().GetRequiredService<INotifier<TContract>>());
        }
    }
}
