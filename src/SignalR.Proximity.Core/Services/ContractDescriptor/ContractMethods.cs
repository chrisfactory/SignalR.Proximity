using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SignalR.Proximity
{
    /// <summary>
    /// The methods of a contract, by key.
    /// </summary>
    internal static class ContractMethods<TContract>
    {
        public static IReadOnlyDictionary<string, MethodInfo> ByKey { get; } =
            typeof(TContract).GetMethods().ToDictionary(MethodDescriptor.GetMethodKey);
    }
}
