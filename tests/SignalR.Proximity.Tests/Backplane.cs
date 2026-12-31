using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace SignalR.Proximity.Tests;

/// <summary>Stands for Redis: what matters is that it is not the lifetime manager of SignalR.</summary>
internal class Backplane<THub>(ILogger<DefaultHubLifetimeManager<THub>> logger) : HubLifetimeManager<THub> where THub : Hub
{
    private readonly DefaultHubLifetimeManager<THub> _m = new(logger);
    public override Task AddToGroupAsync(string c, string g, CancellationToken t = default) => _m.AddToGroupAsync(c, g, t);
    public override Task OnConnectedAsync(HubConnectionContext c) => _m.OnConnectedAsync(c);
    public override Task OnDisconnectedAsync(HubConnectionContext c) => _m.OnDisconnectedAsync(c);
    public override Task RemoveFromGroupAsync(string c, string g, CancellationToken t = default) => _m.RemoveFromGroupAsync(c, g, t);
    public override Task SendAllAsync(string n, object?[] a, CancellationToken t = default) => _m.SendAllAsync(n, a, t);
    public override Task SendAllExceptAsync(string n, object?[] a, IReadOnlyList<string> e, CancellationToken t = default) => _m.SendAllExceptAsync(n, a, e, t);
    public override Task SendConnectionAsync(string c, string n, object?[] a, CancellationToken t = default) => _m.SendConnectionAsync(c, n, a, t);
    public override Task SendConnectionsAsync(IReadOnlyList<string> c, string n, object?[] a, CancellationToken t = default) => _m.SendConnectionsAsync(c, n, a, t);
    public override Task SendGroupAsync(string g, string n, object?[] a, CancellationToken t = default) => _m.SendGroupAsync(g, n, a, t);
    public override Task SendGroupExceptAsync(string g, string n, object?[] a, IReadOnlyList<string> e, CancellationToken t = default) => _m.SendGroupExceptAsync(g, n, a, e, t);
    public override Task SendGroupsAsync(IReadOnlyList<string> g, string n, object?[] a, CancellationToken t = default) => _m.SendGroupsAsync(g, n, a, t);
    public override Task SendUserAsync(string u, string n, object?[] a, CancellationToken t = default) => _m.SendUserAsync(u, n, a, t);
    public override Task SendUsersAsync(IReadOnlyList<string> u, string n, object?[] a, CancellationToken t = default) => _m.SendUsersAsync(u, n, a, t);
}
