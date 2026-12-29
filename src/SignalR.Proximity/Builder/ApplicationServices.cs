using System;

namespace SignalR.Proximity
{
    /// <summary>
    /// The services of the application, for the end points: they have their own container.
    /// </summary>
    internal sealed class ApplicationServices
    {
        public ApplicationServices(IServiceProvider provider) => Provider = provider;

        public IServiceProvider Provider { get; }
    }
}
