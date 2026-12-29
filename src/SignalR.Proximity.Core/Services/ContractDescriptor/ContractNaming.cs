using System;
using System.Collections.Generic;
using System.Linq;

namespace SignalR.Proximity
{
    /// <summary>
    /// The names used on the wire. This file is compiled both in the library, which reads contracts by reflection,
    /// and in the TypeScript generator, which reads them with Roslyn: the rule is written here and nowhere else.
    /// It gives what MethodInfo.ToString() has always given, because deployed clients use it: changing it cuts them off.
    /// </summary>
    internal static class ContractNaming
    {
        private static readonly HashSet<string> _shortNames = new HashSet<string>(
            new[] { "Void", "Boolean", "Char", "SByte", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "IntPtr", "UIntPtr", "Single", "Double" }
            .Select(n => "System." + n));

        /// <summary>The key of a method, such as "Void Send(System.String, Int32)".</summary>
        public static string Method(TypeName returnType, string name, IEnumerable<TypeName> parameterTypes) =>
            returnType.InSignature + " " + name + "(" + string.Join(", ", parameterTypes.Select(p => p.InSignature)) + ")";

        /// <summary>The name of a type that is not an array.</summary>
        /// <param name="containingNamespace">The namespace, empty when there is none.</param>
        /// <param name="names">The metadata names of the type and of the types around it, outermost first.</param>
        /// <param name="typeArguments">The names of all type arguments, those of the outermost type first.</param>
        public static TypeName Type(string? containingNamespace, IReadOnlyList<string> names, IReadOnlyCollection<TypeName> typeArguments)
        {
            var full = string.Join("+", names);
            if (!string.IsNullOrEmpty(containingNamespace))
                full = containingNamespace + "." + full;
            if (typeArguments.Count > 0)
                full += "[" + string.Join(",", typeArguments.Select(a => a.Full)) + "]";
            // Reflection shortens nested types and primitives, but only outside of type arguments.
            var isShort = names.Count > 1 || _shortNames.Contains(full);
            return new TypeName(full, isShort ? names[names.Count - 1] : full);
        }

        /// <summary>The name of an array type.</summary>
        public static TypeName Array(TypeName element, int rank)
        {
            var suffix = "[" + new string(',', rank - 1) + "]";
            return new TypeName(element.Full + suffix, element.InSignature + suffix);
        }
    }

    /// <summary>
    /// The two names of a type, depending on where it is written.
    /// </summary>
    internal readonly struct TypeName
    {
        public TypeName(string full, string inSignature)
        {
            Full = full;
            InSignature = inSignature;
        }

        public string Full { get; }

        public string InSignature { get; }
    }
}
