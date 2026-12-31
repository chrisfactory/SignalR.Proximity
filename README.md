# SignalR.Proximity

[![CI status](https://github.com/chrisfactory/SignalR.Proximity/workflows/CI/badge.svg)](https://github.com/chrisfactory/SignalR.Proximity/actions/workflows/ci-build-analysis.yml?query=branch%3Amaster)

| Package | Version | Install it in |
|:---|:---|:---|
| [SignalR.Proximity](https://www.nuget.org/packages/SignalR.Proximity/) | [![NuGet version](https://img.shields.io/nuget/v/SignalR.Proximity.svg)](https://www.nuget.org/packages/SignalR.Proximity/) | the .NET applications that send or receive |
| [SignalR.Proximity.Hosting](https://www.nuget.org/packages/SignalR.Proximity.Hosting/) | [![NuGet version](https://img.shields.io/nuget/v/SignalR.Proximity.Hosting.svg)](https://www.nuget.org/packages/SignalR.Proximity.Hosting/) | the ASP.NET Core application that hosts the hub |
| [SignalR.Proximity.AspNetCore.Extensions](https://www.nuget.org/packages/SignalR.Proximity.AspNetCore.Extensions/) | [![NuGet version](https://img.shields.io/nuget/v/SignalR.Proximity.AspNetCore.Extensions.svg)](https://www.nuget.org/packages/SignalR.Proximity.AspNetCore.Extensions/) | an ASP.NET Core application that sends, to target the user of the current request |
| [SignalR.Proximity.TS.ContractGenerator](https://www.nuget.org/packages/SignalR.Proximity.TS.ContractGenerator/) | [![NuGet version](https://img.shields.io/nuget/v/SignalR.Proximity.TS.ContractGenerator.svg)](https://www.nuget.org/packages/SignalR.Proximity.TS.ContractGenerator/) | the project of the contracts, for TypeScript clients |
| [SignalR.Proximity.Core](https://www.nuget.org/packages/SignalR.Proximity.Core/) | [![NuGet version](https://img.shields.io/nuget/v/SignalR.Proximity.Core.svg)](https://www.nuget.org/packages/SignalR.Proximity.Core/) | usually nowhere: the first two bring it |
| [@signalr-proximity/client](https://www.npmjs.com/package/@signalr-proximity/client) | [![npm version](https://img.shields.io/npm/v/@signalr-proximity/client)](https://www.npmjs.com/package/@signalr-proximity/client) | the TypeScript or JavaScript applications |

Version 11 needs .NET 11, version 10 needs .NET 10.

**SignalR without writing a hub.** A plain C# interface is the contract: senders call its methods, receivers implement it. No hub class, no method names in strings, and the same code whether the hub is on the network or in your own program.

- **Typed**: the compiler checks what you send and what you receive.
- **Targeted**: all, others, users, groups or one connection.
- **.NET and TypeScript**: the TypeScript of a contract is generated at each build.
- **Ordered**: what a connection sends arrives in the order of the calls, and errors are never silent.

## Quick start
**1. The contract**, shared by everyone. Its methods return `void`.
```csharp
public interface IChat
{
    void Say(string from, string text);
}
```
**2. The server**
```bash
dotnet add package SignalR.Proximity.Hosting
```
```csharp
using SignalR.Proximity.Hosting;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSignalR();
builder.Services.AddProximity();

var app = builder.Build();
app.MapProximity<IChat>();
app.Run();
```
**3. A client**
```bash
dotnet add package SignalR.Proximity
```
```csharp
using Microsoft.Extensions.DependencyInjection;
using SignalR.Proximity;

var services = new ServiceCollection();
services.AddProximity((_, p) => p.AddEndPoint("https://localhost:5001"));
var endPoint = services.BuildServiceProvider().GetRequiredService<IProximityEndPoint>();

var cnx = endPoint.Connect<IChat>();
cnx.Client.Attach(new Screen());                                     // receive
await cnx.StartAsync();
await cnx.Notifier.ToAll().NotifyAsync(t => t.Say("Ada", "hello"));  // send
Console.ReadLine();
await cnx.StopAsync();

class Screen : IChat
{
    public void Say(string from, string text) => Console.WriteLine($"{from}: {text}");
}
```
Complete applications, ASP.NET Core, WPF and React, are in the [samples](https://github.com/chrisfactory/SignalR.Proximity/tree/master/sample).

## Sending
Choose who receives, then call the contract:
```csharp
await cnx.Notifier.ToAll().NotifyAsync(t => t.MyNotification("hello"));
await cnx.Notifier.ToOthers().NotifyAsync(t => t.MyNotification("hello"));
await cnx.Notifier.ToUsers("ada", "grace").NotifyAsync(t => t.MyNotification("hello"));
await cnx.Notifier.ToGroups("red", "blue").NotifyAsync(t => t.MyNotification("hello"));
```
While it serves a web request, an ASP.NET Core application can target the user who makes it, on all their connections, without writing their name. With the package `SignalR.Proximity.AspNetCore.Extensions`, wherever the hub is:
```csharp
builder.Services.AddHttpContextAccessor();
...
await cnx.Notifier.ToCurrentUser().NotifyAsync(t => t.MyNotification("hello"));
```
The name is the one the `IUserIdProvider` of the application gives for this request; by default, the claim `NameIdentifier`. When the hub is elsewhere, both applications must name a user the same way. Anywhere else, as in a background service, there is no current user and it is an error: keep the user with the work to do, and call `ToUsers(user)`. A user who has no connection by then receives nothing, and it is not an error.

Everything a connection sends leaves in the order of the calls. Two ways to send:
```csharp
await cnx.Notifier.ToAll().NotifyAsync(t => t.MyNotification("hello"));         // does not wait: errors are logged
await cnx.Notifier.ToAll().NotifyAndWaitAsync(t => t.MyNotification("hello"));  // waits for the server: errors are thrown
```
Both accept an `async` action. Its calls leave together once it is over, and its own errors are thrown:
```csharp
await cnx.Notifier.ToAll().NotifyAsync(async t => t.MyNotification(await LoadAsync()));
```
### A state that changes often
A progress may change hundreds of times per second, while only its latest value matters. `AtMostEvery` sends the first one at once, then no more than one per delay, and the last one always arrives:
```csharp
await cnx.Notifier.ToUsers("ada").AtMostEvery(TimeSpan.FromSeconds(1)).NotifyAsync(t => t.Progress(42));
```
- **A call only replaces the one that waits** on the same connection, for the same targets, with the same method. When a method tells the state of several things, name each of them, or they replace each other: `AtMostEvery(delay, key: file.Name)`.
- **What is sent to the same targets without `AtMostEvery` does not overtake what waits**: `Finished` arrives after the last `Progress`. Send `Finished` without `AtMostEvery`, and name the targets the same way: `ToAll()` may overtake what waits for `ToUsers("ada")`.
- **During a cut, the latest call waits** for the connection to come back, instead of being lost as others are. When the cut hides whether it had arrived, it leaves again: it may arrive twice, even after `Finished`. If the connection does not come back, the error goes to the logger.
- `StopAsync` sends what waits. Errors go to the logger, as for any `NotifyAsync`. `NotifyAndWaitAsync` is refused: a call that is replaced has no result.

### Errors and order
An error is a closed connection, or a refusal of the server. Those of `NotifyAsync` go to the logger of the application, in the category `SignalR.Proximity.INotifier`, as everything the connection has to say that nobody awaits: an error of a receiver or of a callback, a refusal, a start that gives up. To replace it for one connection:
```csharp
await cnx.StartAsync(config => config.Notifier.SetLogger(logger));
await cnx.StartAsync(config => config.Notifier.SetLogger(error => { /* in the background, not in the thread of a window */ }));
```
Without any logger, they go to `System.Diagnostics.Trace`. `StopAsync` first sends what is left, until its cancellation token, or until nothing has left for five seconds; a program that ends without it loses it. No more than 10,000 notifications can wait: the next ones are errors for `NotifyAsync`, while `NotifyAndWaitAsync` waits for its turn.

Messages follow each other without waiting for the answer of the server, up to 100 notifications at a time. When the server refuses one call of an action, the others are sent all the same. Two options of SignalR on the server matter here: raising `MaximumParallelInvocationsPerClient` loses the order, and `MaximumReceiveMessageSize`, 32 KB by default, cuts a remote client that sends a larger message. Local connections have no such limit.

With several servers linked by Redis, the order is kept for one target. Two messages sent to different targets, a user then everyone for instance, may cross.

## Receiving
```csharp
public class Inbox : IMyNotificationContract
{
    public void MyNotification(string message) { /* a message has arrived */ }
}

var inbox = new Inbox();
cnx.Client.Attach(inbox);
await cnx.Client.JoinGroupsAsync("red");    // once the connection is started
...
await cnx.Client.QuitGroupsAsync("red");
cnx.Client.Detach(inbox);
```
After a cut of the network, the connection comes back by itself and joins its groups again; the policy of the server is evaluated again, and a refusal goes to the logger. What was sent during the cut is lost: read it again when the connection is ready, the first time included.
```csharp
cnx.OnConnected(() => RefreshAsync());
using var follow = cnx.OnStateChanged(state => ShowBanner(state));   // Disposing it ends the calls
```
Subscribe before `StartAsync`. `cnx.State` gives the current state.

Ready means that the server can reach the connection: what it sends from then on arrives. `StartAsync`, the state `Connected` and `OnConnected` all wait for this moment. A server that is absent, falls meanwhile or does not answer within the `ServerTimeout` of SignalR (30 seconds) is a failed attempt: the retry policy chooses the next one.

The callbacks run in the background: go through the `Dispatcher` to touch a WPF window. Their errors go to the logger. A local connection waits for this moment too, without time limit. It is never cut, and calls `OnConnected` once.

### When the server is absent, or refuses
By default, the .NET client gives up on an absent server after about ten minutes; [the TypeScript one](https://github.com/chrisfactory/SignalR.Proximity/tree/master/src/SignalR.Proximity.TS#settings) has its own delays. For an application that stays open, choose to keep trying:
```csharp
services.AddProximity((_, p) => p.AddEndPoint(b => b.UseUrlBase("https://hub.example").KeepConnected()));

cnx.OnRefused(refusal => ShowSignIn());
await cnx.StartAsync();   // lasts until the server is there; false when it refuses
```
| The server | With `KeepConnected()` | By default |
|---|---|---|
| is absent, restarting, too slow (5xx, 429) | never gives up, at most 30 seconds between two attempts | gives up after the last delay |
| refuses: 401, 403, 404 before any connection, a page to sign in instead of an answer | calls `OnRefused`, then stops | calls `OnRefused` once, and goes on |

A refusal comes from the authorizations of the server: a hub without `RequireAuthorization()` never answers 401 nor 403. `refusal.StatusCode` tells which one. After a cut, the first 401 is followed by one more attempt, for a session that the application has just renewed. A 404 after a successful connection is a server being replaced: the client waits for it. Without any `OnRefused`, a refusal goes to the logger. An error of your own `AccessTokenProvider`, or of the hub while it opens the connection (`OnConnectedAsync`), is not a refusal: it goes to the logger once, and the attempts go on.

`UseRetryPolicy` takes your own delays instead. When the negotiation of SignalR is skipped, a refusal cannot be told from an absent server.

After `StopAsync`, a refusal, or once the retry policy has given up, `StartAsync` starts anew: join the groups again. A connection keeps the identity it had when it opened: when the person changes, stop it then start it.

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

### Security
By default, a contract is open to anyone who reaches the server. For a contract that is not public:
```csharp
app.MapProximity<IAlerts>(p => p
        .ReceiveOnly()
        .AllowOrigins("https://app.example")
        .CloseWhenSessionExpires())
   .RequireAuthorization();
```
| Protection | Without it |
|---|---|
| HTTPS | the messages and the session can be read on the way |
| `RequireAuthorization()` | anyone connects |
| `ReceiveOnly()` | any client writes to any other |
| `UseGroupPolicy(...)` | a client joins any group whose name it knows |
| `AllowOrigins(...)` | a page from another origin opens a connection with the cookie of its visitor: CORS does not apply to WebSockets, and `SameSite` stops neither another port of the same machine nor a subdomain |
| `CloseWhenSessionExpires()` | a connection goes on receiving after the end of the session that opened it |
| `MaxConnectionsPerUser`, `LimitConnectionsPerUser(...)` | one account opens connections until the server is slow for everybody |
| `IProximityManagement`, below | the connections stay open after a sign-out |

- **`AllowOrigins`** answers 403 to the other origins, on the negotiation and on every transport. List every origin that serves your pages, that of the hub included. Programs that are not browsers send no origin: only an authorization stops them. A page from another origin needs CORS as well: call `UseCors` before `UseAuthorization`.
- **`CloseWhenSessionExpires`** needs an authentication that tells when it expires, as cookies and JWT do. The client comes back by itself when the session has been renewed, and is refused otherwise. The date is strict: the five minutes of tolerance of `JwtBearer` do not extend it. A cookie that slides does not extend a connection already open: it is closed at the first date, then comes back with the new cookie.
- **The limits of connections** are off until you set them, for all the contracts together, for one of them, or both:
  ```csharp
  builder.Services.AddProximity(o => o.MaxConnectionsPerUser = 100);
  app.MapProximity<IAlerts>(p => p.LimitConnectionsPerUser(20));
  ```
  A user is the one of `ToUsers`, with all their sessions and devices: 100 leaves room for many tabs, but count higher when several screens or servers share one account. One more connection gets a 429, and those that are open stay. With `KeepConnected()`, the client connects by itself once there is room. A connection whose network is lost without a word keeps its place until the server notices, 30 seconds by default. Connections to monitoring and management count as the others. Visitors without a name are not counted, and each server counts its own. Only connections are limited: against floods of requests, add the rate limiter of ASP.NET Core.
- None of them applies to the local connections of the program. Nothing was tried with Azure SignalR Service, where only the negotiation reaches your server: `AllowOrigins` is checked there, but do not rely on `CloseWhenSessionExpires`.
- **When the content is sensitive, send only an identifier**, and let the receiver ask your API for the rest: it checks the rights of the moment.

### Monitoring and managing the connections
Two contracts are like the others, but about the connections themselves: their hubs do what they are asked instead of passing it on. Map the ones you need, each with its own authorization of ASP.NET Core:
```csharp
builder.Services.AddAuthorization(o =>
{
    o.AddPolicy("CanMonitor", p => p.RequireRole("support", "admin"));
    o.AddPolicy("CanDisconnect", p => p.RequireRole("admin"));
});
...
app.MapProximityMonitoring().RequireAuthorization("CanMonitor");
app.MapProximityManagement().RequireAuthorization("CanDisconnect");
```
Any participant that they accept uses them, .NET or TypeScript. The target is made of users, of groups, of clients or of everyone, on all the contracts or on some of them.

**To see who is connected**, `IProximityMonitoring`:
```csharp
class Screen : IProximityMonitoring       // only write the methods that interest you
{
    public void Listed(ProximityConnectionInfo[] connections) { /* the answer to List */ }
    public void Connected(ProximityConnectionInfo connection) { }
    public void Disconnected(ProximityConnectionInfo connection, bool requested) { }   // requested: through IProximityManagement
}

var monitoring = endPoint.Connect<IProximityMonitoring>();
monitoring.Client.Attach(new Screen());
monitoring.OnConnected(() => monitoring.Notifier.ToAll().NotifyAsync(m => m.List()));   // again after each cut
await monitoring.StartAsync();
```
Each `ProximityConnectionInfo` gives the user, the contract, the groups, the transport, the identifier of the connection and when it was opened. A machine that vanishes is seen as disconnected after the timeout of SignalR, 30 seconds by default.

**To disconnect**, `IProximityManagement`. A connection keeps the identity it had when it was opened, even after a sign-out:
```csharp
var management = endPoint.Connect<IProximityManagement>();
await management.StartAsync();
await management.Notifier.ToUsers("ada").NotifyAndWaitAsync(m => m.Disconnect());                              // ends once it is done
await management.Notifier.ToGroups("red").NotifyAndWaitAsync(m => m.Disconnect(ContractName.Of<IChat>()));
```
Several clients may have the same name. To cut only one of them, target its `ConnectionId`:
```csharp
await management.Notifier.ToClients(connection.ConnectionId).NotifyAndWaitAsync(m => m.Disconnect());
```
- **Every device of a user is cut**, and those whose session is still accepted come back at once: signing out on one computer does not sign out the phone.
- **Refusing the old session is up to the application.** The clients come back by themselves, with the session they have by then: sign out first, or change the rights first. A cookie of ASP.NET Core stays valid after `SignOutAsync` for whoever kept a copy of it: to block an account, check it on the server, in `OnValidatePrincipal` for instance. When a sign-out answers with a new cookie, cut after the response (`Response.OnCompleted`), or the page comes back before it has received it.
- **What is sent to a user who is disconnected is lost**, and it is not an error. The work being done for them goes on.

For both:
- **When people sign in with a cookie, add `AllowOrigins`**, as for any other contract: `MapProximityManagement(p => p.AllowOrigins("https://admin.example"))`. Otherwise a page from another origin acts with the rights of its visitor.
- **Without an authorization, only the program of the hub is accepted.** With one, whoever is accepted sees, or disconnects, anybody.
- **The connections to these two hubs are neither shown nor cut**, even those of a user who is disconnected. They are closed when their authentication expires. The local connections of the program are neither shown nor cut either.
- **With several servers that share their messages**, through Redis for instance, a disconnection asked on one is passed on to the others. `NotifyAndWaitAsync` ends once the server that is asked is done and has told the others. It throws, after ten seconds at most, when it could not tell them. A server that has itself lost Redis at that moment misses the disconnection, and nobody is told: refusing the old session, as above, is what protects. When Redis is down, an application takes up to five seconds more to start.
- **Applications that share a Redis each need their own `ChannelPrefix`.** Otherwise a disconnection asked in one also reaches the users of the same name in the others, even when they have no contract in common.
- **A contract is named to a server that maps it**: `Disconnect(contracts)` is refused by a server that does not know the contract, even when another one does.
- **The list and the changes only concern the server that is asked.** Ask each one. So do the disconnections without such a link between the servers, and with Azure SignalR Service.
- `ReceiveOnly(except: ...)` applies to them as to the others: it restricts what an accepted client may ask.
- A screen too slow to follow is closed after 10,000 waiting messages. It comes back by itself: ask the list again in `OnConnected`, as above.
- Clients come back after a cut when they are connected to ASP.NET Core itself. Nothing was tried with Azure SignalR Service, where a cut may end the connection for good.
- A group is the one joined with `JoinGroupsAsync`.

## Where the hub is
The code that uses a contract does not know where the hub is. Only the registration changes:
```csharp
// The hub is elsewhere: the application is a client, connected through the network.
services.AddProximity((_, p) => p.AddEndPoint("https://hub.example"));

// The hub is mapped in this very program: nothing goes through the network.
services.AddProximity((_, p) => p.AddLocalEndPoint());
```
An application may have several end points: give the others a name, and get them from `IProximityEndPointProvider`.
```csharp
services.AddProximity((_, p) => p.AddEndPoint("https://hub.example").AddEndPoint("billing", "https://billing.example"));
...
var bills = provider.Connect<IBills>("billing");
```
Only the address of the server is used: when the hubs are behind a prefix, add `UsePatternBase("/realtime")`.

Everywhere else, the same `IProximityEndPoint`:
```csharp
var cnx = endPoint.Connect<IMyNotificationContract>();
await cnx.StartAsync();                      // once the hub is mapped
cnx.Client.Attach(this);
await cnx.Client.JoinGroupsAsync("red");
await cnx.Notifier.ToGroups("red").NotifyAsync(t => t.MyNotification("hello"));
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
It is only known by local connections: elsewhere, and when SignalR uses a backplane such as Redis, `Current` is null. An exception thrown by a receiver, local or not, is written to the logs and does not reach the sender nor the other receivers.

With several servers and no backplane, a program only receives what goes through its own hub, as any client connected to it.

Sending is not an acknowledgement of receipt: an empty group, or a client that has left, is not an error.

## JSON
Messages have their own JSON form, the one of the generated TypeScript, with nothing to configure. The JSON options of SignalR (`AddJsonProtocol`, `AddNewtonsoftJsonProtocol`) and of the application have no effect on the form of contracts, and are not changed. Only one thing goes through: a hub that uses Newtonsoft rounds a `decimal` to about 17 digits.

| Subject | Default | TypeScript |
|---|---|---|
| Property names | camelCase | `fullName` |
| Enums | C# name, as text | `"Waiting" \| "InProgress"` |
| `[Flags]` enums | names, as `"Read, Write"` | `string` |
| `string?`, `int?` | `null` is sent | `string \| null` |
| Dictionaries | keys unchanged | `Record<string, T>` |
| `Guid`, dates, `TimeSpan`, `Uri` | text | `string` |
| `byte[]` | base64 text | `string` |
| `long`, `ulong`, `decimal` | number | `number`, inexact beyond 2^53 |
| `object`, `JsonElement` | as is | `unknown` |

`[JsonPropertyName]` and `[JsonIgnore]` are respected. A form chosen by a `[JsonConverter]` is `unknown` in TypeScript. A type without translation (a polymorphic type, a tuple, a union, a `[JsonNamingPolicy]`...) fails the build of a contract that generates TypeScript.

Another form can be chosen for a contract, or for a whole assembly with `[assembly: ProximityJson(...)]`:
```csharp
[ProximityJson(Naming = ProximityJsonNaming.Unchanged, Enums = ProximityJsonEnums.Number)]
public interface IMyNotificationContract { ... }
```

### MessagePack
It works as in SignalR: install `Microsoft.AspNetCore.SignalR.Protocols.MessagePack`, and add the protocol to the hub and to each end point, local ones included.
```csharp
services.AddSignalR().AddMessagePackProtocol();
services.AddProximity((_, p) => p.AddEndPoint(b => b
        .UseUrlBase("https://hub.example")
        .ConfigureHubConnectionBuilder(h => h.AddMessagePackProtocol())));
```
- `[ProximityJson]` does not apply: MessagePack has its own form, with the names of C#.
- `NotifyAsync` does not copy the objects: do not change one that you have just sent, use `NotifyAndWaitAsync` or send another. With JSON, the message leaves as it was at the time of the call.
- All the participants of a contract must use the same protocol. SignalR does not translate between them: from a JSON client to a MessagePack one, messages are lost or arrive empty, without any error. The TypeScript client only speaks JSON.

## TypeScript contracts
Install `SignalR.Proximity.TS.ContractGenerator` in the project of the contracts, and give each contract its file, relative to the C# file:
```csharp
[ProximityTypeScriptCodeSync("../my-app/src/IMyNotificationContract.ts")]
public interface IMyNotificationContract { ... }
```
The file holds the interface, the types it uses and one object, which opens the contract from a page the way .NET does:
```ts
import { ProximityEndPoint } from "@signalr-proximity/client";
import { myNotificationContract } from "./IMyNotificationContract";

const endPoint = new ProximityEndPoint("https://hub.example");
const cnx = endPoint.connect(myNotificationContract);
cnx.client.attach({ MyNotification: message => console.log(message) });
await cnx.start();
await cnx.client.joinGroups("red");
await cnx.notifier.toGroups("red", "blue").MyNotification("hello");
```
Each build writes the files that are missing or outdated, and fails when it cannot. The editor alone writes nothing.

To check in a CI that the committed files are up to date, without writing them:
```bash
dotnet build -p:ProximityTypeScriptVerify=true
```

## Migrating from 10.x
.NET method names do not change on the wire, but the JSON of the arguments does:
- TypeScript contracts with numbers, booleans, lists, arrays, nullable or nested types had wrong method names: they only worked from page to page. Regenerate them, and deploy the pages with the server;
- a server or a .NET client that configured nothing now sends enums as text instead of numbers. Clients of version 10 cannot read them: upgrade them together, or keep numbers with `[ProximityJson(Enums = ProximityJsonEnums.Number)]`;
- when names were kept as in C# with `AddJsonProtocol(o => o.PayloadSerializerOptions.PropertyNamingPolicy = null)`, that option no longer has any effect on contracts. Choose `Naming = ProximityJsonNaming.Unchanged`, or regenerate the TypeScript and adapt the code that reads it;
- converters added to `AddJsonProtocol` no longer apply to contracts: put `[JsonConverter]` on the type;
- an argument is written as the type of its parameter: what a derived class adds is no longer sent, unless the base class declares it with `[JsonDerivedType]`, which contracts that generate TypeScript do not support;
- a TypeScript contract is one object, `myNotificationContract`, instead of `myNotificationContractPath` and `myNotificationContractSignatures`. `ProximityEndPoint` replaces `ProximityBuilder`: `endPoint.connect(contract)`, then `client.attach` instead of `attachClient`, and `notifier.toUsers("a")` instead of `createNotifier` with `"Notify.Users"`. A path given to `withPath` goes to `endPoint.connect(contract, path)`;
- the TypeScript client loads directly in Node too. Import everything from `@signalr-proximity/client`: its inner files, such as `@signalr-proximity/client/dist/...`, are closed;
- generated TypeScript types are interfaces instead of classes, and use the names that are really sent;
- `MapProximity` returns the endpoint instead of the route builder: chained `MapProximity` calls become separate calls;
- overrides of `ProximityHub<T>.Interact` return `Task`;
- `JoinGroupsAsync` and `QuitGroupsAsync` throw when the connection is closed or the server refuses. They used to do nothing;
- the hub refuses a method that its contract does not have: upgrade the server first when a contract gains methods. It used to pass anything on;
- a contract that generates TypeScript fails the build when it has properties, events, generic methods or [types without translation](#json). This used to be a warning, or a wrong file;
- `NotifyAsync` still does not wait for the server, but its errors are now logged and the order is kept. No more than 10,000 can wait, and `StopAsync` first sends what is left. `NotifyAndWaitAsync` waits until the server has written to the connections it targets;
- `IConnection` has new members, to add to your own implementations and test doubles: `State`, `OnConnected`, `OnStateChanged` and `OnRefused`. So has `INotifierCaller`: `NotifyAsync` with an `async` action, and `NotifyAndWaitAsync`;
- `IClient.Dettach` is now `Detach`, and does what it says. The class `IProximityBuilderExtentions` is now `IProximityBuilderExtensions`;
- the settings given to `ConfigureHttpConnection` and `ConfigureHubConnectionBuilder` add up, and a header given twice takes the last value. Only the last call used to count, so a setting given to `Connect` removed the access token of the end point;
- an end point that does not exist is an `InvalidOperationException` that names it, instead of a `NullReferenceException`;
- the public class `NotifierDispatchProxy` is gone, and `IProximityHubBuilder<,>.Build()` returns the endpoint;
- `StartAsync` returns, and `start()` too, once the server can reach the connection, a round trip later than before. The work done in `OnConnectedAsync` of a custom hub is part of this wait;
- `start()` in TypeScript tries again when the first connection fails, with the delays of `withAutomaticReconnect`;
- `StopAsync` ends a `StartAsync` that is still trying, which returns false;
- `NotifyAsync` waits for the end of an `async` action, then sends its calls together. An `async void` method is refused.

## Help
- A question or a bug: [open an issue](https://github.com/chrisfactory/SignalR.Proximity/issues).
- A vulnerability: [report it in private](https://github.com/chrisfactory/SignalR.Proximity/security/advisories/new), not in an issue.
- What changed: [releases](https://github.com/chrisfactory/SignalR.Proximity/releases).

## Contributing
Open an issue before a large change. To build and test, with the .NET 11 SDK and Node.js 22:
```bash
npm --prefix tests/interop ci
npm --prefix tests/interop test
dotnet test tests/SignalR.Proximity.Tests
```
To make the packages as they are published, and try them in empty projects:
```bash
./tests/packaging/pack.sh 11.0.0-test
dotnet run tests/packaging/Check.cs -- packages 11.0.0-test
```

## How to get it
Use NuGet Package Manager to install the package or use any of the following commands in NuGet Package Manager Console.
```
PM> Install-Package SignalR.Proximity
PM> Install-Package SignalR.Proximity.Hosting
PM> Install-Package SignalR.Proximity.AspNetCore.Extensions
PM> Install-Package SignalR.Proximity.TS.ContractGenerator
```
For TypeScript/React clients:
```bash
npm install @signalr-proximity/client
```

## License
[MIT](https://github.com/chrisfactory/SignalR.Proximity/blob/master/LICENSE)
