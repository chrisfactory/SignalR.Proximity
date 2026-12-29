using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SignalR.Proximity
{
    /// <summary>
    /// The methods of a contract, inherited ones included, by key.
    /// </summary>
    internal static class ContractMethods<TContract>
    {
        public static IReadOnlyDictionary<string, MethodInfo> ByKey { get; } = Read();

        private static Dictionary<string, MethodInfo> Read()
        {
            var methods = new Dictionary<string, MethodInfo>();
            foreach (var type in typeof(TContract).GetInterfaces().Prepend(typeof(TContract)))
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                    if (!method.IsSpecialName && !method.IsGenericMethod)
                    {
                        var key = MethodDescriptor.GetMethodKey(method);
                        // The same method may come from several interfaces, but two methods cannot share a key.
                        if (!methods.TryAdd(key, method) && !SameParameters(methods[key], method))
                            throw new NotSupportedException($"Two methods of '{typeof(TContract)}' cannot be told apart, both are '{key}': rename one.");
                    }
            return methods;
        }

        private static bool SameParameters(MethodInfo a, MethodInfo b) =>
            a.GetParameters().Select(p => p.ParameterType).SequenceEqual(b.GetParameters().Select(p => p.ParameterType));
    }
}
