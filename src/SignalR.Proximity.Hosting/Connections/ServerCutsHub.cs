using Microsoft.AspNetCore.SignalR;

namespace SignalR.Proximity.Hosting
{
    /// <summary>Names what the servers tell each other. Never mapped: no client can reach it.</summary>
    internal sealed class ServerCutsHub : Hub { }
}
