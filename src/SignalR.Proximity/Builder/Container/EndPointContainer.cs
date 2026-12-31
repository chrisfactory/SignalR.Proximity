using System;
using System.Collections.Generic;

namespace SignalR.Proximity
{
    internal class EndPointContainer : IEndPointContainer
    {
        private readonly Dictionary<string, Lazy<IProximityEndPoint>> _endPoints = new Dictionary<string, Lazy<IProximityEndPoint>>();
        public EndPointContainer(IEnumerable<ContainerKeyValue> containers)
        {
            foreach (var builderKV in containers)
                if (!_endPoints.TryAdd(builderKV.Key, builderKV.Value))
                    throw new InvalidOperationException($"Several end points are named '{builderKV.Key}': give each its own name.");
        }
        public Lazy<IProximityEndPoint>? Get(string name)
        {
            _endPoints.TryGetValue(name, out Lazy<IProximityEndPoint>? endPoint);
            return endPoint;
        }
    }
}
