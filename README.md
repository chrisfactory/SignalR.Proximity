# SignalR.Proximity

SignalR.Proximity is a .Net library 
 

## Usage 
Instantiate connexions
```csharp
using SignalR.Proximity;

var cnx = endPointProvider.Connect<IMyNotificationContract>();
await cnx.StartAsync();
```
Send messages
```csharp
await cnx.Notifier.ToAll().NotifyAsync(t=> t.MyNotification("hello word"));
//or
await cnx.Notifier
         //Define here your target scope
         .ToGroups("My groupe","Auther Groupe","...") 
         //'t' is an proxy instance of IMyNotificationContract 
         .NotifyAsync(t => t.MyNotification("hello word"));
```
Receive messages
```csharp
using SignalR.Proximity;

public class SampleClass : IMyNotificationContract
{
  ...
  cnx.Client.Attach(this);
  await cnx.Client.JoinGroupsAsync("My groupe");
  ..
  public void MyNotification(string message)
  {
      //Receive message callback here!
  }
}
```
## Server: who may speak
```csharp
builder.Services.AddSignalR();
builder.Services.AddProximity();
...
app.MapProximity<IMyNotificationContract>();
```
A contract is used in one of two modes:

| Mode | How | Consequence |
|---|---|---|
| **Between clients** (default) | `MapProximity<T>()` | Any connected client may call any method of the contract on any user, group or connection. Receivers cannot tell a client from the server: do not trust such a message. |
| **Receive only** | `MapProximity<T>(p => p.ReceiveOnly())` | A client that notifies is refused with a `HubException`. |

Prefer *receive only* as soon as the server is the only source. An application server connected as a client is recognized by its authenticated identity: `ReceiveOnly(except: c => c.User?.IsInRole("server") == true)`.

In both modes a client may join any group whose name it knows, and then receives its messages. Restrict it with a policy, evaluated on the server:
```csharp
app.MapProximity<IMyNotificationContract>(p => p
        .UseGroupPolicy(r => r.User?.IsInRole(r.Group) == true))
   .RequireAuthorization();
```
When one group of a `JoinGroupsAsync` call is refused, none is joined and the call fails with a `HubException`.

## Where the hub is
The code that uses a contract does not know where the hub is. Only the registration changes:
```csharp
// The hub is elsewhere: the application is a client, connected through the network.
services.AddProximity((_, p) => p.AddEndPoint("https://hub.example"));

// The hub is mapped in this very program: nothing goes through the network.
services.AddProximity((_, p) => p.AddLocalEndPoint());
```
Everywhere else, the same `IProximityEndPoint`:
```csharp
var cnx = endPoint.Connect<IMyNotificationContract>();
await cnx.StartAsync();                      // once the hub is mapped
cnx.Client.Attach(this);
await cnx.Client.JoinGroupsAsync("My groupe");
await cnx.Notifier.ToGroups("My groupe").NotifyAsync(t => t.MyNotification("hello word"));
```
A local connection is a participant like the others: it has a `ConnectionId`, `ToAll` comes back to it, `ToOthers` does not, and it goes through the same serialization, so two participants never share an object. The differences:
- it is trusted: `ReceiveOnly` and `UseGroupPolicy` do not apply to it. A remote application server gets the same rights from its identity, see above;
- starting it on a contract that no hub serves throws at once;
- among the HTTP options, only the headers are used.

In a contract method, the program can know who sent the message, without trusting any argument:
```csharp
public void MyNotification(string message)
{
    var from = ProximitySender.Current;   // from?.UserIdentifier, from?.ConnectionId
}
```
It is only known by local connections: elsewhere, and when SignalR uses a backplane such as Redis, `Current` is null. An exception thrown by a subscriber is written to the logs and does not reach the sender nor the other receivers.

With several servers and no backplane, a program only receives what goes through its own hub, as any client connected to it.

Sending is not an acknowledgement of receipt: an empty group, or a client that has left, is not an error.

Go to [samples](https://github.com/chrisfactory/SignalR.Proximity/tree/master/sample) for more details..
## Contributing
Working progress..

How to get it
--------------------------------
Use NuGet Package Manager to install the package or use any of the following commands in NuGet Package Manager Console.
 
[![Nuget.org client](http://img.shields.io/nuget/v/SignalR.Proximity.svg)](https://www.nuget.org/packages/SignalR.Proximity/)
```	
PM> Install-Package SignalR.Proximity
```
[![Nuget.org web app](http://img.shields.io/nuget/v/SignalR.Proximity.Hosting.svg)](https://www.nuget.org/packages/SignalR.Proximity.Hosting/)
```	 
PM> Install-Package SignalR.Proximity.Hosting
```
[![Nuget.org TS Generator](http://img.shields.io/nuget/v/SignalR.Proximity.TS.ContractGenerator.svg)](https://www.nuget.org/packages/SignalR.Proximity.TS.ContractGenerator/)
```
PM> Install-Package SignalR.Proximity.TS.ContractGenerator
```
For TypeScript/React clients:
[![npm version](https://img.shields.io/npm/v/@signalr-proximity/client)](https://www.npmjs.com/package/@signalr-proximity/client)
```bash
npm install @signalr-proximity/client
```
## Status
[![CI status](https://github.com/chrisfactory/SignalR.Proximity/workflows/CI/badge.svg)](https://github.com/chrisfactory/SignalR.Proximity/actions/workflows/ci-build-analysis.yml?query=branch%3Amaster)

[![Publish status](https://github.com/chrisfactory/SignalR.Proximity/workflows/publish-nuget/badge.svg)](https://github.com/chrisfactory/SignalR.Proximity/actions/workflows/release.yml)
## License
[MIT](https://choosealicense.com/licenses/mit/)