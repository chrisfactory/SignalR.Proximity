using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Linq;

namespace SignalR.Proximity.TS.ContractGenerator
{
    /// <summary>
    /// Finds what a contract cannot contain, so that the build fails instead of a message being lost at run time.
    /// </summary>
    internal static class ContractProblems
    {
        private static readonly DiagnosticDescriptor Unsupported = new DiagnosticDescriptor(
            "PRXGEN002", "Unsupported Proximity contract", "'{0}' cannot be used in a Proximity contract: {1}",
            "ProximityGenerator", DiagnosticSeverity.Error, isEnabledByDefault: true);

        private static readonly DiagnosticDescriptor LostResult = new DiagnosticDescriptor(
            "PRXGEN004", "Proximity contract method with a result", "'{0}' should return void: the .NET client refuses to send it, and nobody receives its result",
            "ProximityGenerator", DiagnosticSeverity.Warning, isEnabledByDefault: true);

        public static List<Diagnostic> Find(INamedTypeSymbol contract)
        {
            var problems = new List<Diagnostic>();
            void Add(ISymbol symbol, string reason) =>
                problems.Add(Diagnostic.Create(Unsupported, symbol.Locations.FirstOrDefault(), symbol.ToDisplayString(), reason));

            if (contract.IsGenericType)
                Add(contract, "a contract cannot be generic");

            var methods = new Dictionary<string, IMethodSymbol>();
            foreach (var member in new[] { contract }.Concat(contract.AllInterfaces).SelectMany(i => i.GetMembers()).Where(m => !m.IsStatic))
            {
                if (member is IPropertySymbol || member is IEventSymbol)
                    Add(member, "only methods are allowed");
                else if (member is IMethodSymbol { MethodKind: MethodKind.Ordinary } method)
                {
                    if (method.IsGenericMethod)
                        Add(method, "a method cannot be generic");
                    if (!method.ReturnsVoid)
                        problems.Add(Diagnostic.Create(LostResult, method.Locations.FirstOrDefault(), method.ToDisplayString()));
                    var key = SymbolNames.Method(method);
                    if (!methods.TryGetValue(key, out var other))
                        methods.Add(key, method);
                    else if (!other.Parameters.Select(p => p.Type).SequenceEqual(method.Parameters.Select(p => p.Type), SymbolEqualityComparer.Default))
                        Add(method, $"it cannot be told apart from another method, both are '{key}'");
                    if (method.Parameters.Any(p => p.RefKind != RefKind.None))
                        Add(method, "a parameter cannot be passed by reference");
                }
            }
            return problems;
        }
    }
}
