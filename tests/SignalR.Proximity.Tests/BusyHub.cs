using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace SignalR.Proximity.Tests;

/// <summary>A server that takes its time between accepting a connection and being able to reach it.</summary>
internal sealed class BusyHub
{
    private readonly ConcurrentQueue<string> _held = new();
    private volatile TaskCompletionSource? _gate;

    /// <summary>The time each connection takes, unless it is held.</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>The connections that have been held, the released ones included.</summary>
    public string[] Held => [.. _held];

    /// <summary>The next connections wait for <see cref="Release"/>.</summary>
    public void Hold() => _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Release()
    {
        var gate = _gate;
        _gate = null;
        gate?.TrySetResult();
    }

    public void AddTo(IServiceCollection services) =>
        services.AddSingleton(this).AddSingleton(typeof(HubLifetimeManager<>), typeof(Manager<>));

    private async Task WaitAsync(string connectionId)
    {
        if (_gate is { } gate)
        {
            _held.Enqueue(connectionId);
            await gate.Task;
        }
        else
            await Task.Delay(Delay);
    }

    private sealed class Manager<THub>(ILogger<DefaultHubLifetimeManager<THub>> logger, BusyHub busy) : DefaultHubLifetimeManager<THub>(logger) where THub : Hub
    {
        public override async Task OnConnectedAsync(HubConnectionContext connection)
        {
            await busy.WaitAsync(connection.ConnectionId);
            await base.OnConnectedAsync(connection);
        }
    }
}
