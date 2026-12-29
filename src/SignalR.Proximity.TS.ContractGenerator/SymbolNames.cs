using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Linq;

namespace SignalR.Proximity.TS.ContractGenerator
{
    /// <summary>
    /// Applies <see cref="ContractNaming"/> to Roslyn symbols.
    /// </summary>
    internal static class SymbolNames
    {
        public static string Method(IMethodSymbol method) =>
            ContractNaming.Method(Type(method.ReturnType), method.MetadataName, method.Parameters.Select(p => Type(p.Type)));

        public static TypeName Type(ITypeSymbol type)
        {
            if (type is IArrayTypeSymbol array)
                return ContractNaming.Array(Type(array.ElementType), array.Rank);
            if (type.TypeKind == TypeKind.Dynamic)
                return new TypeName("System.Object", "System.Object");
            if (type is not INamedTypeSymbol symbol)
                return new TypeName(type.Name, type.Name);

            var named = symbol.TupleUnderlyingType ?? symbol;
            var containingNamespace = named.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : null;
            var names = new List<string>();
            var arguments = new List<TypeName>();
            for (var current = named; current != null; current = current.ContainingType)
            {
                names.Insert(0, current.MetadataName);
                arguments.InsertRange(0, current.TypeArguments.Select(Type));
            }
            return ContractNaming.Type(containingNamespace, names, arguments);
        }
    }
}
