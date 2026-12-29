using Proximity.Tests.Contracts;

namespace SignalR.Proximity.Tests;

internal class TextReceiver(Func<string, string>? read = null) : ITestContract
{
    private readonly List<string> _received = [];

    public string[] Received { get { lock (_received) return [.. _received]; } }

    public void Text(string value)
    {
        value = read?.Invoke(value) ?? value;
        lock (_received) _received.Add(value);
    }

    public void TwoTexts(string first, string second) => Text($"{first}|{second}");
}
