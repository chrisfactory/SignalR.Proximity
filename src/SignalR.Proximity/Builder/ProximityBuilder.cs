using Microsoft.Extensions.DependencyInjection;
using System;

namespace SignalR.Proximity
{
    internal class ProximityBuilder : IProximityBuilder
    {
        public ProximityBuilder(IServiceProvider applicationServices)
        {
            ApplicationServices = applicationServices;
            Services = new ServiceCollection();
        }
        /// <summary>
        /// Gets the services of the application, which are not those of the builder.
        /// </summary>
        internal IServiceProvider ApplicationServices { get; }

        public IServiceCollection Services { get; }

        public IProximityEndPointProvider Build()
        {
            Services.AddSingleton<IEndPointContainer, EndPointContainer>();
            Services.AddSingleton<IProximityEndPointProvider, ProximityEndPointProvider>();
            return Services.BuildServiceProvider().GetRequiredService<IProximityEndPointProvider>();
        }
    }
}
