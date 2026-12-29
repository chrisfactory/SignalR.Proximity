using System;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SignalR.Proximity
{
    /// <summary>
    /// Writes the names of enums, except those that have their own converter: converters of the options would hide it.
    /// </summary>
    internal sealed class EnumNames : JsonConverterFactory
    {
        private readonly JsonStringEnumConverter _names = new JsonStringEnumConverter();

        public override bool CanConvert(Type type) => type.IsEnum && !type.IsDefined(typeof(JsonConverterAttribute), false);

        public override JsonConverter? CreateConverter(Type type, JsonSerializerOptions options) => _names.CreateConverter(type, options);
    }

    /// <summary>
    /// Converts the arguments of a contract. They cross SignalR as <see cref="JsonElement"/>, which it copies untouched
    /// whatever its own JSON options are.
    /// </summary>
    internal static class ContractJson<TContract>
    {
        private static readonly JsonSerializerOptions Options = Create(
            typeof(TContract).GetCustomAttribute<ProximityJsonAttribute>()
            ?? typeof(TContract).Assembly.GetCustomAttribute<ProximityJsonAttribute>()
            ?? new ProximityJsonAttribute());

        public static object?[] Write(MethodInfo method, object?[] arguments)
        {
            var parameters = method.GetParameters();
            var result = new object?[arguments.Length];
            for (var i = 0; i < result.Length; i++)
                result[i] = JsonSerializer.SerializeToElement(arguments[i], parameters[i].ParameterType, Options);
            return result;
        }

        public static object?[] Read(MethodInfo method, object?[] arguments)
        {
            var parameters = method.GetParameters();
            var result = new object?[parameters.Length];
            for (var i = 0; i < result.Length; i++)
                result[i] = ((JsonElement)arguments[i]!).Deserialize(parameters[i].ParameterType, Options);
            return result;
        }

        private static JsonSerializerOptions Create(ProximityJsonAttribute settings)
        {
            var options = new JsonSerializerOptions
            {
                PropertyNamingPolicy = settings.Naming == ProximityJsonNaming.CamelCase ? JsonNamingPolicy.CamelCase : null,
                PropertyNameCaseInsensitive = true,
            };
            if (settings.Enums == ProximityJsonEnums.Name)
                options.Converters.Add(new EnumNames());
            return options;
        }
    }
}
