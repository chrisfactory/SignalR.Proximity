using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace SignalR.Proximity.Tests;

/// <summary>Drives the real TypeScript client (tests/interop) in a Node process, one JSON line per event.</summary>
internal sealed class NodeClient : IAsyncDisposable
{
    private readonly Process _process;
    private readonly ConcurrentQueue<JsonElement> _events = new();
    private readonly ConcurrentQueue<string> _errors = new();
    private readonly SemaphoreSlim _writing = new(1);

    private NodeClient(Process process) => _process = process;

    /// <summary>What Node wrote to its error output.</summary>
    public string[] Errors => [.. _errors];

    /// <summary>Messages received by the attached handler: { method, args }.</summary>
    public JsonElement[] Received => [.. _events.Where(e => e.GetProperty("event").GetString() == "received")];

    /// <summary>The successive states of the connection.</summary>
    public string[] States => [.. Named("state").Select(e => e.GetProperty("state").GetString()!)];

    public JsonElement[] Named(string name) => [.. _events.Where(e => e.GetProperty("event").GetString() == name)];

    /// <summary>Values that the handler read through the generated types.</summary>
    public string[] Read => [.. _events.Where(e => e.GetProperty("event").GetString() == "read").Select(e => e.GetProperty("value").GetString()!)];

    public static async Task<NodeClient> StartAsync(string baseUrl, bool keepConnected = false, string logger = "", string path = "", int[]? delays = null, int? serverTimeout = null, bool waits = false, bool withToken = false)
    {
        var directory = Repository.PathOf("InteropDirectory");
        var script = Path.Combine(directory, "out", "client.mjs");
        Assert.True(File.Exists(script), $"{script} is missing: run 'npm ci' then 'npm test' in tests/interop first.");
        var process = Process.Start(new ProcessStartInfo("node", [script, baseUrl, keepConnected ? "keepConnected" : JsonSerializer.Serialize(delays), logger, path, $"{serverTimeout}", waits ? "waits" : "", withToken ? "token" : ""])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false),
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        })!;
        var client = new NodeClient(process);
        process.OutputDataReceived += (_, e) => { if (e.Data?.StartsWith('{') == true) client._events.Enqueue(JsonDocument.Parse(e.Data).RootElement); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) client._errors.Enqueue(e.Data); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await client.WaitAsync("ready");
        return client;
    }

    /// <summary>Runs a command that must succeed, and returns its result as text.</summary>
    public async Task<string> GetAsync(string command, params object?[] args)
    {
        var done = await RunAsync(command, args);
        Assert.False(done.TryGetProperty("error", out var error), $"{command}: {error}");
        return done.TryGetProperty("result", out var result) ? result.ToString() : "";
    }

    /// <summary>Runs a command of the script and waits for its result.</summary>
    public async Task<JsonElement> RunAsync(string command, params object?[] args)
    {
        var id = Guid.NewGuid().ToString();
        await _writing.WaitAsync();
        try
        {
            await _process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { id, command, args }));
            await _process.StandardInput.FlushAsync();
        }
        finally
        {
            _writing.Release();
        }
        return await WaitAsync("done", id);
    }

    private async Task<JsonElement> WaitAsync(string name, string? id = null)
    {
        JsonElement? found = null;
        await Eventually.TrueAsync(() =>
        {
            Assert.False(_process.HasExited, "Node stopped: " + string.Join('\n', _errors));
            foreach (var e in _events)
                if (e.GetProperty("event").GetString() == name && (id == null || e.GetProperty("id").GetString() == id))
                    found = e;
            return found != null;
        }, $"No '{name}' event from Node. {string.Join('\n', _errors)}");
        return found!.Value;
    }

    public async ValueTask DisposeAsync()
    {
        _process.StandardInput.Close();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await _process.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException) { _process.Kill(entireProcessTree: true); }
        _process.Dispose();
    }
}
