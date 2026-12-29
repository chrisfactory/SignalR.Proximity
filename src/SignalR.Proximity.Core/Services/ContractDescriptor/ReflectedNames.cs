using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SignalR.Proximity
{
    /// <summary>
    /// Applies <see cref="ContractNaming"/> to reflection.
    /// </summary>
    internal static class ReflectedNames
    {
        public static string Method(MethodInfo method) =>
            method.IsGenericMethod
                ? method.GetGenericMethodDefinition().ToString()!
                : ContractNaming.Method(Type(method.ReturnType), method.Name, method.GetParameters().Select(p => Type(p.ParameterType)));

        private static TypeName Type(Type type)
        {
            if (type.IsArray)
                return ContractNaming.Array(Type(type.GetElementType()!), type.GetArrayRank());
            if (type.IsGenericParameter || type.HasElementType)
                return new TypeName(type.Name, type.Name);

            var names = new List<string>();
            for (var current = type; current != null; current = current.DeclaringType)
                names.Insert(0, current.Name);
            return ContractNaming.Type(type.Namespace, names, type.GetGenericArguments().Select(Type).ToArray());
        }
    }
}
