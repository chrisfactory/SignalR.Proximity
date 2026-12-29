using Microsoft.CodeAnalysis;
using System.Linq;

namespace SignalR.Proximity.TS.ContractGenerator
{
    /// <summary>
    /// The JSON form of a contract, read as the library does at run time.
    /// </summary>
    internal sealed class JsonSettings
    {
        private const string AttributeName = "SignalR.Proximity.ProximityJsonAttribute";

        public bool CamelCase { get; private set; } = true;

        public bool EnumNames { get; private set; } = true;

        public static JsonSettings Of(INamedTypeSymbol contract)
        {
            var settings = new JsonSettings();
            var attribute = contract.GetAttributes().Concat(contract.ContainingAssembly.GetAttributes())
                .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == AttributeName);
            if (attribute != null)
                foreach (var argument in attribute.NamedArguments)
                {
                    // Both enums have their default at 0.
                    var isDefault = argument.Value.Value is 0;
                    if (argument.Key == "Naming") settings.CamelCase = isDefault;
                    if (argument.Key == "Enums") settings.EnumNames = isDefault;
                }
            return settings;
        }

        public string PropertyName(string name) => CamelCase ? ToCamelCase(name) : name;

        /// <summary>Same result as System.Text.Json.JsonNamingPolicy.CamelCase, which is not available here.</summary>
        private static string ToCamelCase(string name)
        {
            var chars = name.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (i < 2 && !char.IsUpper(chars[i]))
                    break;
                if (i > 0 && i + 1 < chars.Length && !char.IsUpper(chars[i + 1]))
                    break;
                chars[i] = char.ToLowerInvariant(chars[i]);
            }
            return new string(chars);
        }
    }
}
