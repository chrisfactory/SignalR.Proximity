using Proximity.Tests.Contracts;

namespace SignalR.Proximity.Tests;

/// <summary>Writes down every call as text.</summary>
internal class TextReceiver(Func<string, string>? read = null) : ITestContract
{
    private readonly List<string> _received = [];

    public string[] Received { get { lock (_received) return [.. _received]; } }

    public void Clear() { lock (_received) _received.Clear(); }

    public void Text(string value)
    {
        value = read?.Invoke(value) ?? value;
        lock (_received) _received.Add(value);
    }

    public void TwoTexts(string first, string second) => Text($"{first}|{second}");
    public void Numbers(int count, bool done, double ratio) => Text(FormattableString.Invariant($"Numbers {count} {done} {ratio}"));
    public void Lists(List<string> names, int[] values, int? optional) => Text($"Lists {string.Join(",", names)} {string.Join(",", values)} {optional?.ToString() ?? "null"}");
    public void Move(Step step) => Text($"Move {step.FullName} {step.State} {step.Note ?? "null"} {step.Total} {step.Day:O}");
    public void All(Everything value, Card? card) => Text($"All {System.Text.Json.JsonSerializer.Serialize(value)} {card}");
    public void Over(string value) => Text($"Over {value}");
    public void Over(string value, int count) => Text($"Over {value} {count}");
    public void Inherited(string value) => Text($"Inherited {value}");
}
