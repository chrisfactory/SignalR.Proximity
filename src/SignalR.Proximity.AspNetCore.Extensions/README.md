# SignalR.Proximity.AspNetCore.Extensions

For an ASP.NET Core application that sends with [SignalR.Proximity](https://www.nuget.org/packages/SignalR.Proximity/), whether the hub is in the same program or elsewhere.

While it serves a web request, the application can target the user who makes it, on all their connections, without writing their name:
```bash
dotnet add package SignalR.Proximity.AspNetCore.Extensions
```
```csharp
using SignalR.Proximity;

builder.Services.AddHttpContextAccessor();
builder.Services.AddProximity((_, p) => p.AddEndPoint("https://hub.example"));   // or AddLocalEndPoint(), when the hub is in this program
...
var cnx = endPoint.Connect<IOrders>();   // endPoint: the IProximityEndPoint of the services
await cnx.StartAsync();

// while it serves a request
await cnx.Notifier.ToCurrentUser().NotifyAsync(t => t.Done(id));
```
- The name is the one the `IUserIdProvider` of the application gives for this request; by default, the claim `NameIdentifier`. When the hub is elsewhere, both applications must name a user the same way.
- Anywhere else, as in a background service, there is no current user and it is an error: keep the user with the work to do, and call `ToUsers(user)`.

## More
[Documentation](https://github.com/chrisfactory/SignalR.Proximity#readme) · [Issues](https://github.com/chrisfactory/SignalR.Proximity/issues) · [Releases](https://github.com/chrisfactory/SignalR.Proximity/releases) · [Report a vulnerability](https://github.com/chrisfactory/SignalR.Proximity/security/advisories/new)
