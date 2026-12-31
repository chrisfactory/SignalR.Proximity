using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SignalR.Proximity
{
    /// <summary>The same JSON, whatever the options of the application are.</summary>
    internal sealed class ProximityConnectionInfoConverter : JsonConverter<ProximityConnectionInfo>
    {
        public override void Write(Utf8JsonWriter writer, ProximityConnectionInfo value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString("connectionId", value.ConnectionId);
            writer.WriteString("userIdentifier", value.UserIdentifier);
            writer.WriteString("contract", value.Contract);
            writer.WriteString("connectedAt", value.ConnectedAt);
            writer.WriteStartArray("groups");
            foreach (var group in value.Groups)
                writer.WriteStringValue(group);
            writer.WriteEndArray();
            writer.WriteString("transport", value.Transport);
            writer.WriteEndObject();
        }

        public override ProximityConnectionInfo Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            var json = document.RootElement;
            return new ProximityConnectionInfo
            {
                ConnectionId = json.GetProperty("connectionId").GetString() ?? "",
                UserIdentifier = json.GetProperty("userIdentifier").GetString(),
                Contract = json.GetProperty("contract").GetString() ?? "",
                ConnectedAt = json.GetProperty("connectedAt").GetDateTimeOffset(),
                Groups = json.GetProperty("groups").EnumerateArray().Select(g => g.GetString() ?? "").ToArray(),
                Transport = json.GetProperty("transport").GetString(),
            };
        }
    }
}
