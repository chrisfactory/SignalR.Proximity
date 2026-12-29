using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;

namespace SignalR.Proximity.Tests;

/// <summary>Knows the request behind each connection, and can cut it as a failing network does.</summary>
internal sealed class Network : IUserIdProvider
{
    private readonly ConcurrentDictionary<string, HttpContext> _requests = new();

    public string? GetUserId(HubConnectionContext connection)
    {
        _requests[connection.ConnectionId] = connection.GetHttpContext()!;
        return null;
    }

    public void Cut(string connectionId) => _requests[connectionId].Abort();
}
