using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Linq;

namespace SignalR.Proximity.TS.ContractGenerator
{
    /// <summary>
    /// What a contract cannot contain: the build fails instead of a message being lost at run time.
    /// </summary>
    internal sealed class ContractProblems
    {
        private static readonly DiagnosticDescriptor UnsupportedMember = new DiagnosticDescriptor(
            "PRXGEN002", "Unsupported Proximity contract", "'{0}' cannot be used in a Proximity contract: {1}",
            "ProximityGenerator", DiagnosticSeverity.Error, isEnabledByDefault: true);

        private static readonly DiagnosticDescriptor UnsupportedType = new DiagnosticDescriptor(
            "PRXGEN003", "Type without TypeScript translation", "'{0}' has no TypeScript translation: {1}",
            "ProximityGenerator", DiagnosticSeverity.Error, isEnabledByDefault: true);

        private static readonly DiagnosticDescriptor LostResult = new DiagnosticDescriptor(
            "PRXGEN004", "Proximity contract method with a result", "'{0}' should return void: the .NET client refuses to send it, and nobody receives its result",
            "ProximityGenerator", DiagnosticSeverity.Warning, isEnabledByDefault: true);

        private readonly List<Diagnostic> _all = new List<Diagnostic>();

        public IReadOnlyList<Diagnostic> All => _all;

        public bool HasErrors => _all.Any(p => p.Severity == DiagnosticSeverity.Error);

        public void AddType(ISymbol owner, string reason) => Add(UnsupportedType, owner, reason);

        public void CheckMembers(INamedTypeSymbol contract)
        {
            if (contract.IsGenericType)
                Add(UnsupportedMember, contract, "a contract cannot be generic");

            var methods = new Dictionary<string, IMethodSymbol>();
            foreach (var member in new[] { contract }.Concat(contract.AllInterfaces).SelectMany(i => i.GetMembers()).Where(m => !m.IsStatic && m.DeclaredAccessibility == Accessibility.Public))
            {
                if (member is IPropertySymbol || member is IEventSymbol)
                    Add(UnsupportedMember, member, "only methods are allowed");
                else if (member is IMethodSymbol { MethodKind: MethodKind.Ordinary } method)
                {
                    if (method.IsGenericMethod)
                        Add(UnsupportedMember, method, "a method cannot be generic");
                    if (!method.ReturnsVoid)
                        _all.Add(Diagnostic.Create(LostResult, method.Locations.FirstOrDefault(), method.ToDisplayString()));
                    var key = SymbolNames.Method(method);
                    if (!methods.TryGetValue(key, out var other))
                        methods.Add(key, method);
                    else if (!other.Parameters.Select(p => p.Type).SequenceEqual(method.Parameters.Select(p => p.Type), SymbolEqualityComparer.Default))
                        Add(UnsupportedMember, method, $"it cannot be told apart from another method, both are '{key}'");
                    if (method.Parameters.Any(p => p.RefKind != RefKind.None))
                        Add(UnsupportedMember, method, "a parameter cannot be passed by reference");
                }
            }
        }

        private void Add(DiagnosticDescriptor descriptor, ISymbol symbol, string reason) =>
            _all.Add(Diagnostic.Create(descriptor, symbol.Locations.FirstOrDefault(), symbol.ToDisplayString(), reason));
    }
}
