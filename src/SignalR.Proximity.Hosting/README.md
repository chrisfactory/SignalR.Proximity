# SignalR.Proximity.Hosting

The server side of [SignalR.Proximity](https://www.nuget.org/packages/SignalR.Proximity/): SignalR without writing a hub. It serves a contract, a plain C# interface, with one line.

```csharp
using SignalR.Proximity.Hosting;

builder.Services.AddSignalR();
builder.Services.AddProximity();
...
app.MapProximity<IChat>();
```

By default, connected clients may notify each other. When the server is the only source, let them receive only, and decide who joins a group:
```csharp
app.MapProximity<IChat>(p => p
        .ReceiveOnly()
        .UseGroupPolicy(r => r.User?.IsInRole(r.Group) == true))
   .RequireAuthorization();
```

Also refuse the pages of other origins, and close the connections whose session has expired:
```csharp
app.MapProximity<IChat>(p => p
        .AllowOrigins("https://app.example")
        .CloseWhenSessionExpires())
   .RequireAuthorization();
```

Two more contracts show the connections of the clients, and cut them after a sign-out for instance. Each has its own authorization:
```csharp
app.MapProximityMonitoring().RequireAuthorization("CanMonitor");
app.MapProximityManagement().RequireAuthorization("CanDisconnect");
```
When people sign in with a cookie, add `AllowOrigins` to these two as well, or a page from another origin acts with the rights of its visitor:
```csharp
app.MapProximityManagement(configureOptions: p => p.AllowOrigins("https://admin.example")).RequireAuthorization("CanDisconnect");
```
Then, from any client that is accepted:
```csharp
await management.Notifier.ToUsers("ada").NotifyAndWaitAsync(m => m.Disconnect());
```

The program that hosts the hub can send and receive too, without going through the network:
```csharp
using SignalR.Proximity;

builder.Services.AddProximity((_, p) => p.AddLocalEndPoint());
```
It then uses the same `IProximityEndPoint` as any other client.

## More
[Documentation](https://github.com/chrisfactory/SignalR.Proximity#readme) · [Issues](https://github.com/chrisfactory/SignalR.Proximity/issues) · [Releases](https://github.com/chrisfactory/SignalR.Proximity/releases) · [Report a vulnerability](https://github.com/chrisfactory/SignalR.Proximity/security/advisories/new)
