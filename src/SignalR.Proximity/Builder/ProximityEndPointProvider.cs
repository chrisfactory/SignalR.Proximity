using System;
namespace SignalR.Proximity
{
    internal class ProximityEndPointProvider : IProximityEndPointProvider
    {
        private readonly IEndPointContainer _container;
        public ProximityEndPointProvider(IEndPointContainer container)
        {
            _container = container;
        }
        public IProximityEndPoint Get()
        {
            return Get(ContainerKeyValue.DefaultContainerName);
        }
        public IProximityEndPoint Get(string name)
        {
            var endPoint = _container.Get(name);
            if (endPoint == null)
                throw new InvalidOperationException(name == ContainerKeyValue.DefaultContainerName
                    ? "There is no default end point: add one without a name, with AddEndPoint, in AddProximity."
                    : $"There is no end point '{name}': add it with AddEndPoint, in AddProximity.");
            return endPoint.Value;
        }
    }
}
