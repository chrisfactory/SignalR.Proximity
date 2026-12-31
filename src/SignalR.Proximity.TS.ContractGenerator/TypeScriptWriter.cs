using Microsoft.CodeAnalysis;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SignalR.Proximity.TS.ContractGenerator
{
    /// <summary>
    /// Writes the TypeScript file of a contract: the types as they are in the JSON messages, the contract,
    /// the signatures of its methods and its path.
    /// </summary>
    internal sealed class TypeScriptWriter
    {
        private const string JsonNamespace = "System.Text.Json.Serialization";

        // Names that a parameter cannot have in TypeScript, although C# accepts them.
        private static readonly HashSet<string> ReservedWords = new HashSet<string>(
            ("arguments await break case catch class const continue debugger default delete do else enum eval export extends false finally for " +
             "function if implements import in instanceof interface let new null package private protected public return static super " +
             "switch this throw true try typeof var void while with yield").Split(' '));

        private static readonly Dictionary<SpecialType, string> SimpleTypes = new Dictionary<SpecialType, string>
        {
            [SpecialType.System_String] = "string",
            [SpecialType.System_Char] = "string",
            [SpecialType.System_DateTime] = "string",
            [SpecialType.System_Boolean] = "boolean",
            [SpecialType.System_Object] = "unknown",
            [SpecialType.System_Byte] = "number",
            [SpecialType.System_SByte] = "number",
            [SpecialType.System_Int16] = "number",
            [SpecialType.System_UInt16] = "number",
            [SpecialType.System_Int32] = "number",
            [SpecialType.System_UInt32] = "number",
            [SpecialType.System_Int64] = "number",
            [SpecialType.System_UInt64] = "number",
            [SpecialType.System_Single] = "number",
            [SpecialType.System_Double] = "number",
            [SpecialType.System_Decimal] = "number",
        };

        private static readonly Dictionary<string, string> KnownTypes = new Dictionary<string, string>
        {
            ["System.Guid"] = "string",
            ["System.DateTimeOffset"] = "string",
            ["System.DateOnly"] = "string",
            ["System.TimeOnly"] = "string",
            ["System.TimeSpan"] = "string",
            ["System.Uri"] = "string",
            ["System.Version"] = "string",
            ["System.Half"] = "number",
            ["System.Int128"] = "number",
            ["System.UInt128"] = "number",
            ["System.Text.Json.JsonElement"] = "unknown",
            ["System.Text.Json.JsonDocument"] = "unknown",
            ["System.Text.Json.Nodes.JsonNode"] = "unknown",
            ["System.Text.Json.Nodes.JsonObject"] = "unknown",
            ["System.Text.Json.Nodes.JsonArray"] = "unknown",
            ["System.Text.Json.Nodes.JsonValue"] = "unknown",
        };

        private readonly INamedTypeSymbol _contract;
        private readonly JsonSettings _json;
        private readonly ContractProblems _problems;
        private readonly Dictionary<ITypeSymbol, string> _names = new Dictionary<ITypeSymbol, string>(SymbolEqualityComparer.IncludeNullability);
        private readonly HashSet<string> _usedNames = new HashSet<string> { "Record", "ProximityContract" };
        private readonly StringBuilder _types = new StringBuilder();

        private TypeScriptWriter(INamedTypeSymbol contract, ContractProblems problems)
        {
            _contract = contract;
            _json = JsonSettings.Of(contract);
            _problems = problems;
            _usedNames.Add(contract.Name);
        }

        /// <summary>Returns the content of the file; it is only usable when no problem was added.</summary>
        public static string Write(INamedTypeSymbol contract, ContractProblems problems) => new TypeScriptWriter(contract, problems).Write();

        private string Write()
        {
            var methods = ContractMethods();
            var prefix = _contract.Name.Length > 1 && _contract.Name[0] == 'I' && !char.IsDigit(_contract.Name[1]) ? _contract.Name.Substring(1) : _contract.Name;
            prefix = char.ToLowerInvariant(prefix[0]) + prefix.Substring(1);
            if (ReservedWords.Contains(prefix))
                prefix += "Contract";

            var contract = new StringBuilder();
            contract.Append($"export interface {_contract.Name} {{\n");
            foreach (var method in methods)
            {
                var parameters = method.Parameters.Select(p => $"{ParameterName(p)}: {TypeOf(p.Type, p)}");
                contract.Append($"    {method.Name}({string.Join(", ", parameters)}): void;\n");
            }
            contract.Append("}\n\n");

            contract.Append($"export const {prefix}: ProximityContract<{_contract.Name}> = {{\n");
            contract.Append($"    path: \"{SymbolNames.Type(_contract).Full.ToLowerInvariant()}\",\n");
            contract.Append("    signatures: {\n");
            foreach (var overloads in methods.GroupBy(m => m.Name))
            {
                var keys = overloads.Select(m => (Key: SymbolNames.Method(m), Count: m.Parameters.Length)).ToList();
                // An overloaded method has several keys: the client picks one from the number of arguments.
                var value = keys.Count == 1
                    ? $"\"{keys[0].Key}\""
                    : "[" + string.Join(", ", keys.Select(k => $"{{ key: \"{k.Key}\", args: {k.Count} }}")) + "]";
                contract.Append($"        {overloads.Key}: {value},\n");
            }
            contract.Append("    },\n};\n");

            return "// Auto-generated by SignalR.Proximity.TS.ContractGenerator\n// Do not edit manually.\n\nimport type { ProximityContract } from \"@signalr-proximity/client\";\n\n" + _types + contract;
        }

        /// <summary>The methods of the contract, inherited ones included.</summary>
        private List<IMethodSymbol> ContractMethods()
        {
            var keys = new HashSet<string>();
            return new[] { _contract }.Concat(_contract.AllInterfaces)
                .SelectMany(i => i.GetMembers().OfType<IMethodSymbol>())
                .Where(m => m.MethodKind == MethodKind.Ordinary && !m.IsStatic && m.DeclaredAccessibility == Accessibility.Public && keys.Add(SymbolNames.Method(m)))
                .ToList();
        }

        private static string ParameterName(IParameterSymbol parameter) =>
            ReservedWords.Contains(parameter.Name) ? parameter.Name + "_" : parameter.Name;

        /// <param name="type">The type to translate.</param>
        /// <param name="owner">The parameter or property that has this type, to report problems on it.</param>
        private string TypeOf(ITypeSymbol type, ISymbol owner)
        {
            if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
                return OrNull(TypeOf(nullable.TypeArguments[0], owner));
            var result = NotNullTypeOf(type, owner);
            return type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated ? OrNull(result) : result;
        }

        private static string OrNull(string type) => type == "unknown" ? type : type + " | null";

        private static string ArrayOf(string type) => type.Contains(" | ") && !type.EndsWith(">", StringComparison.Ordinal) ? $"({type})[]" : type + "[]";

        private string NotNullTypeOf(ITypeSymbol type, ISymbol owner)
        {
            if (SimpleTypes.TryGetValue(type.SpecialType, out var simple))
                return simple;
            if (type.TypeKind == TypeKind.Dynamic)
                return "unknown";
            return type switch
            {
                IArrayTypeSymbol array => ArrayTypeOf(array, owner),
                INamedTypeSymbol named when type.TypeKind != TypeKind.Error => NamedTypeOf(named, owner),
                _ => Unsupported(type, owner, "it is not a data type"),
            };
        }

        private string ArrayTypeOf(IArrayTypeSymbol array, ISymbol owner)
        {
            if (array.Rank > 1)
                return Unsupported(array, owner, "System.Text.Json does not write arrays with several dimensions");
            // Bytes travel as base64.
            return array.ElementType.SpecialType == SpecialType.System_Byte ? "string" : ArrayOf(TypeOf(array.ElementType, owner));
        }

        private string NamedTypeOf(INamedTypeSymbol type, ISymbol owner)
        {
            var fullName = SymbolNames.Type(type).Full;
            if (KnownTypes.TryGetValue(fullName, out var known))
                return known;
            // A converter decides the form, which the generator cannot know.
            if (JsonAttribute(type, "JsonConverterAttribute") is { } converter && !WritesEnumNames(converter, type) && (_json.EnumNames || type.TypeKind != TypeKind.Enum))
                return "unknown";
            if (type.TypeKind == TypeKind.Enum)
                return Declared(type, owner, WriteEnum);
            if (type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.UnionAttribute"))
                return Unsupported(type, owner, "a union is not known by the generator");
            if (CollectionTypeOf(type, owner) is { } collection)
                return collection;
            if (fullName.StartsWith("System.", StringComparison.Ordinal))
                return Unsupported(type, owner, "this .NET type is not known by the generator");
            return type.TypeKind is TypeKind.Class or TypeKind.Struct or TypeKind.Interface
                ? Declared(type, owner, WriteObject)
                : Unsupported(type, owner, "it is not a data type");
        }

        private string? CollectionTypeOf(INamedTypeSymbol type, ISymbol owner)
        {
            var interfaces = type.AllInterfaces.Insert(0, type);
            var dictionary = interfaces.FirstOrDefault(i => IsGeneric(i, "IDictionary") || IsGeneric(i, "IReadOnlyDictionary"));
            if (dictionary != null)
                return $"Record<string, {TypeOf(dictionary.TypeArguments[1], owner)}>";
            var enumerable = interfaces.FirstOrDefault(i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T);
            return enumerable == null ? null : ArrayOf(TypeOf(enumerable.TypeArguments[0], owner));
        }

        private static bool IsGeneric(INamedTypeSymbol type, string name) =>
            type.IsGenericType && type.Name == name && type.ContainingNamespace.ToDisplayString() == "System.Collections.Generic";

        private string Unsupported(ITypeSymbol type, ISymbol owner, string reason)
        {
            _problems.AddType(owner, $"type '{type.ToDisplayString()}', {reason}");
            return "never";
        }

        /// <summary>Writes the type the first time it is met, and returns its name.</summary>
        private string Declared(INamedTypeSymbol type, ISymbol owner, Func<INamedTypeSymbol, string, string> write)
        {
            type = (INamedTypeSymbol)type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
            if (_names.TryGetValue(type, out var name))
                return name;

            name = ShortName(type);
            if (_usedNames.Contains(name))
                name = new string(SymbolNames.Type(type).Full.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).TrimEnd('_');
            var candidate = name;
            for (var i = 2; !_usedNames.Add(name); i++)
                name = candidate + i.ToString(CultureInfo.InvariantCulture);
            _names.Add(type, name);

            var text = write(type, name);
            _types.Append(text).Append('\n');
            return name;
        }

        /// <summary>Such as "Order", or "PageOfOrder" for Page&lt;Order&gt;.</summary>
        private static string ShortName(ITypeSymbol type)
        {
            if (type is IArrayTypeSymbol array)
                return ShortName(array.ElementType) + "Array";
            if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
                return ShortName(nullable.TypeArguments[0]) + "OrNull";
            var name = type.Name;
            if (type is INamedTypeSymbol { TypeArguments.Length: > 0 } generic)
                name += "Of" + string.Join("And", generic.TypeArguments.Select(ShortName));
            return type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated ? name + "OrNull" : name;
        }

        private string WriteEnum(INamedTypeSymbol type, string name)
        {
            var isFlags = type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.FlagsAttribute");
            var values = type.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue).ToList();

            if (!_json.EnumNames)
            {
                if (JsonAttribute(type, "JsonConverterAttribute") != null)
                    _problems.AddType(type, "its JsonConverter contradicts ProximityJsonEnums.Number");
                var comment = string.Join(", ", values.Select(v => $"{v.Name} = {Convert.ToString(v.ConstantValue, CultureInfo.InvariantCulture)}"));
                var numbers = values.Select(v => Convert.ToString(v.ConstantValue, CultureInfo.InvariantCulture)).Distinct();
                return $"/** {comment} */\nexport type {name} = {(isFlags || values.Count == 0 ? "number" : string.Join(" | ", numbers))};\n";
            }

            var names = values.Select(v => Quote(JsonAttribute(v, "JsonStringEnumMemberNameAttribute")?.ConstructorArguments[0].Value as string ?? v.Name));
            // Combined flags are written "A, B".
            return $"export type {name} = {(isFlags || values.Count == 0 ? "string" : string.Join(" | ", names))};\n";
        }

        private string WriteObject(INamedTypeSymbol type, string name)
        {
            foreach (var attribute in new[] { "JsonPolymorphicAttribute", "JsonDerivedTypeAttribute", "JsonNumberHandlingAttribute", "JsonNamingPolicyAttribute" })
                if (JsonAttribute(type, attribute) != null)
                    _problems.AddType(type, $"{attribute} is not supported");
            if (JsonAttribute(type, "JsonIgnoreAttribute") is { } ignored && ConditionOf(ignored) == Always)
                _problems.AddType(type, "JsonIgnore needs a condition on a type");

            var text = new StringBuilder($"export interface {name} {{\n");
            foreach (var member in JsonMembers(type))
            {
                foreach (var attribute in new[] { "JsonExtensionDataAttribute", "JsonNumberHandlingAttribute", "JsonNamingPolicyAttribute" })
                    if (JsonAttribute(member, attribute) != null)
                        _problems.AddType(member, $"{attribute} is not supported");

                var memberType = member is IPropertySymbol property ? property.Type : ((IFieldSymbol)member).Type;
                var hasOwnForm = JsonAttribute(member, "JsonConverterAttribute") is { } converter && !WritesEnumNames(converter, memberType);
                var jsonName = JsonAttribute(member, "JsonPropertyNameAttribute")?.ConstructorArguments[0].Value as string ?? _json.PropertyName(member.Name);
                var optional = IgnoreCondition(member, type) is WhenWritingDefault or WhenWritingNull or WhenWriting ? "?" : "";
                text.Append($"    {(IsIdentifier(jsonName) ? jsonName : Quote(jsonName))}{optional}: {(hasOwnForm ? "unknown" : TypeOf(memberType, member))};\n");
            }
            return text.Append("}\n").ToString();
        }

        /// <summary>JsonStringEnumConverter on a property changes nothing when the contract already writes names.</summary>
        private bool WritesEnumNames(AttributeData converter, ITypeSymbol type)
        {
            if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
                type = nullable.TypeArguments[0];
            return _json.EnumNames && type.TypeKind == TypeKind.Enum && converter.ConstructorArguments.Length == 1
                && converter.ConstructorArguments[0].Value is INamedTypeSymbol { Name: "JsonStringEnumConverter" } names
                && names.ContainingNamespace.ToDisplayString() == JsonNamespace;
        }

        // Values of System.Text.Json.Serialization.JsonIgnoreCondition.
        private const int Never = 0, Always = 1, WhenWritingDefault = 2, WhenWritingNull = 3, WhenWriting = 4;

        /// <summary>The choice of the member, otherwise the one of the type that is written.</summary>
        private static int IgnoreCondition(ISymbol member, INamedTypeSymbol type)
        {
            var attribute = JsonAttribute(member, "JsonIgnoreAttribute") ?? JsonAttribute(type, "JsonIgnoreAttribute");
            return attribute == null ? Never : ConditionOf(attribute);
        }

        private static int ConditionOf(AttributeData ignore) =>
            ignore.NamedArguments.FirstOrDefault(a => a.Key == "Condition").Value.Value is int value ? value : Always;

        /// <summary>The members that System.Text.Json writes, inherited ones included.</summary>
        private static IEnumerable<ISymbol> JsonMembers(INamedTypeSymbol type)
        {
            var levels = new List<INamedTypeSymbol>();
            for (var level = type; level != null && level.SpecialType != SpecialType.System_Object && level.SpecialType != SpecialType.System_ValueType; level = level.BaseType)
                levels.Add(level);
            if (type.TypeKind == TypeKind.Interface)
                levels.AddRange(type.AllInterfaces);

            var seen = new HashSet<string>();
            var result = new List<ISymbol>();
            foreach (var level in levels)
                foreach (var member in level.GetMembers())
                {
                    if (member.IsStatic || member.IsImplicitlyDeclared && member is IFieldSymbol)
                        continue;
                    var included = JsonAttribute(member, "JsonIncludeAttribute") != null;
                    var isWritten = member switch
                    {
                        IPropertySymbol p => !p.IsIndexer && p.GetMethod != null && (included || p.GetMethod.DeclaredAccessibility == Accessibility.Public),
                        IFieldSymbol => included,
                        _ => false,
                    };
                    // A member hidden or overridden by a more derived one appears once.
                    if (isWritten && seen.Add(member.Name) && IgnoreCondition(member, type) != Always)
                        result.Add(member);
                }
            return result;
        }

        /// <summary>Or an attribute that derives from it, which System.Text.Json treats alike.</summary>
        private static AttributeData? JsonAttribute(ISymbol symbol, string name) => symbol.GetAttributes().FirstOrDefault(a =>
        {
            for (var type = a.AttributeClass; type != null; type = type.BaseType)
                if (type.Name == name && type.ContainingNamespace.ToDisplayString() == JsonNamespace)
                    return true;
            return false;
        });

        private static bool IsIdentifier(string name) =>
            name.Length > 0 && !char.IsDigit(name[0]) && name.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '$');

        private static string Quote(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}
