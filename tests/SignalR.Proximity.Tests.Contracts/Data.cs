using System.Text.Json;
using System.Text.Json.Serialization;

namespace Proximity.Tests.Contracts;

public enum State { Waiting, InProgress }

[Flags]
public enum Rights { None = 0, Read = 1, Write = 2 }

public class Step
{
    public required string FullName { get; set; }
    public State State { get; set; }
    public string? Note { get; set; }
    public long Total { get; set; }
    public DateOnly Day { get; set; }
}

public record Card(string Title);

public class Page<T>
{
    public List<T> Items { get; set; } = [];
}

public abstract class Entity
{
    public Guid Id { get; set; }
}

/// <summary>Every kind of member the generator translates.</summary>
public class Everything : Entity
{
    public byte Byte { get; set; }
    public short Short { get; set; }
    public ulong ULong { get; set; }
    public decimal Decimal { get; set; }
    public char Char { get; set; }
    public byte[] Bytes { get; set; } = [];
    public DateTime DateTime { get; set; }
    public DateTimeOffset DateTimeOffset { get; set; }
    public TimeOnly Time { get; set; }
    public TimeSpan Duration { get; set; }
    public Uri? Link { get; set; }
    public JsonElement Raw { get; set; }
    public object? Any { get; set; }
    public int? Count { get; set; }
    public State? State { get; set; }
    public Rights Rights { get; set; }
    public Card? Card { get; set; }
    public List<string?> Names { get; set; } = [];
    public State[] States { get; set; } = [];
    public Dictionary<string, int?> Scores { get; set; } = [];
    public Dictionary<State, List<Card>> ByState { get; set; } = [];
    public Page<Card> Page { get; set; } = new();
    public Page<int?> Numbers { get; set; } = new();
    public Everything? Parent { get; set; }
    public string URLPath { get; set; } = "";
    [JsonPropertyName("custom-name")] public string Renamed { get; set; } = "";
    [JsonIgnore] public string Secret { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Optional { get; set; }
}
