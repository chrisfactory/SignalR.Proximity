# @signalr-proximity/client

The TypeScript client of [SignalR.Proximity](https://github.com/chrisfactory/SignalR.Proximity#readme): a C# interface is the contract between .NET applications and web pages, without writing a hub.

It is a thin layer over `@microsoft/signalr`, with the same steps as the .NET client.

## Installation
```bash
npm install @signalr-proximity/client @microsoft/signalr
```

## The contract
It is generated from C#. In the project of the contracts, install the NuGet package `SignalR.Proximity.TS.ContractGenerator` and give the contract its file:
```csharp
using SignalR.Proximity;

[ProximityTypeScriptCodeSync("../my-app/src/IOrders.ts")]
public interface IOrders { void Changed(Guid order); }
```
Each build writes the interface, the types it uses and one object, `orders`, that holds everything the client needs.

## Connecting, receiving, sending
```ts
import { ProximityEndPoint } from "@signalr-proximity/client";
import { orders } from "./IOrders";

const endPoint = new ProximityEndPoint("https://hub.example");   // once
const cnx = endPoint.connect(orders);                            // once per contract

cnx.client.attach({ Changed: order => refresh(order) });
await cnx.start();
await cnx.notifier.toAll().Changed(id);
await cnx.stop();
```
- The object to attach must have every method of the contract. To stop receiving, give the same object to `cnx.client.detach`.
- Messages leave in the order of the calls, as they were at the time of the call. `stop()` first sends what is left, and gives up when nothing has left for five seconds.
- The targets are `toAll`, `toAllExcept`, `toOthers`, `toUsers`, `toGroups`, `toGroupExcept`, `toOthersInGroup` and `toClients`, as in .NET.
- When the server maps the hub on a path of its own, with `UsePatternProvider` for example, give it: `endPoint.connect(orders, "/orders")`.
- An overloaded method is chosen from the number of arguments.

## Errors and logs
Await a send to wait for the server, and to receive its error: closed connection, refusal of the server. Do not await it to go on at once: its error then goes to the logger.
```ts
try { await cnx.notifier.toAll().Changed(id); }   // NotifyAndWaitAsync in .NET
catch (error) { /* closed connection, refusal... */ }

cnx.notifier.toAll().Changed(id);                  // NotifyAsync in .NET: the error goes to the logger
```
`start`, `joinGroups` and `quitGroups` follow the same rule. The logger is the console, unless the end point has another one:
```ts
endPoint.withLogger(error => report(error));       // a function, for these errors
endPoint.withLogger(logger);                       // an ILogger of @microsoft/signalr: also receives what SignalR writes
```
No more than 10,000 sends can wait for their turn: the next ones fail, `joinGroups` and `quitGroups` included.

What the connection has to say goes there too: an error of a method that you attach or of a callback, a refusal after a cut. Each message names the contract.

## Groups
```ts
await cnx.client.joinGroups("red", "blue");   // once the connection is started
await cnx.client.quitGroups("red");
```
When the server refuses one group, none is joined and the call fails. After a cut, the client joins its groups again by itself: the server evaluates its policy again, and a refusal is logged. After `stop()`, or once the client has given up, `start()` starts anew: join the groups again.

## Monitoring and managing the connections
When the server maps these hubs and authorizes the user, `monitoringContract` and `managementContract` are contracts like the others:
```typescript
import { managementContract, monitoringContract } from "@signalr-proximity/client";
import { orders } from "./IOrders";

const monitoring = endPoint.connect(monitoringContract);
monitoring.client.attach({
    List: () => { },
    Listed: connections => show(connections),
    Connected: connection => add(connection),
    Disconnected: (connection, requested) => remove(connection),
});
monitoring.onConnected(() => monitoring.notifier.toAll().List());            // again after each cut
await monitoring.start();

const management = endPoint.connect(managementContract);
await management.start();
await management.notifier.toUsers("ada").Disconnect();                       // every contract
await management.notifier.toUsers("ada").Disconnect([orders.path]);           // only this one
await management.notifier.toClients(connection.connectionId).Disconnect();   // only this client
```

## Settings
They belong to the end point, and apply to the connections opened afterwards:
```ts
const endPoint = new ProximityEndPoint("https://hub.example")
    .keepConnected()                                                   // waits for an absent server
    .configureConnection(o => o.accessTokenFactory = () => getToken()) // the HTTP options of SignalR
    .withUserName("JohnDoe");                                          // "username" header and query string: proves nothing
```
**A state that changes often**, such as a progress: no more than one message per delay, in milliseconds. The first one leaves at once, and the last one always arrives, even after a cut.
```ts
cnx.notifier.atMostEvery(1000).toUsers("ada").Progress(42);
cnx.notifier.atMostEvery(1000, file.name).toUsers("ada").Progress(42);   // several files do not replace each other
```
Send the end without `atMostEvery`: it does not overtake the last progress. After a cut, the last progress may arrive again, even after the end. These calls return nothing to wait for. Errors go to the logger.

**Staying connected.** The same rule applies to the first `start()` and after each cut:
- by default, the client tries at once, then after 2, 10 and 30 seconds, and gives up;
- `keepConnected()` tries for as long as the server is absent, at most 30 seconds apart, and stops when it refuses. `await cnx.start()` then lasts until the server is there;
- `withAutomaticReconnect` takes your own delays, or an `IRetryPolicy` of `@microsoft/signalr`.

`stop()` ends the attempts.

**When the server refuses.** It answers 401, 403, 404, or a page to sign in: trying again is useless until something changes.
```ts
cnx.onRefused(refusal => { if (refusal.statusCode === 401) location.href = "/login"; });
```
- At the first `start()`, a refusal ends the attempts and makes `start()` fail.
- After a cut, `keepConnected()` stops too, after one more attempt for a first 401: the session may just have been renewed. By default, the attempts go on until the last delay, and the refusal is told once.
- A 404 after a cut is a server being replaced: it goes to the logger once, and the client waits. With `keepConnected()`, a later `start()` waits too.
- Without any `onRefused`, a refusal after a cut goes to the logger.
- An error of your own `accessTokenFactory`, or of the hub while it opens the connection, is not a refusal: it goes to the logger once, and the attempts go on.

`start()` starts anew: join the groups again. While the connection comes back by itself, it fails: wait for `onConnected`. When a page skips the negotiation of SignalR, or is redirected to another site, the browser hides the reason: a refusal then looks like an absent server.

An attempt succeeds once the server can reach the page: what it sends from then on arrives. `start()`, the state `"Connected"` and `onConnected` all wait for this moment. A server that falls meanwhile, or does not answer within `cnx.hubConnection.serverTimeoutInMilliseconds` (30 seconds), is a failed attempt like any other.

**Knowing when it is back.** What is sent during a cut is lost: read your data again each time the connection is ready, groups joined again, the first time included.
```ts
cnx.onConnected(() => refreshAll());
const end = cnx.onStateChanged(state => showBanner(state));   // "Connecting", "Connected", "Reconnecting", "Disconnected"
end();                                                         // no longer called
```
Subscribe before `start()`. `cnx.state` gives the current state. An error of a callback is logged, and stops neither the others nor the connection.

`cnx.hubConnection` is the connection of SignalR, for what this library does not cover.

## More
[Documentation](https://github.com/chrisfactory/SignalR.Proximity#readme) · [Issues](https://github.com/chrisfactory/SignalR.Proximity/issues) · [Releases](https://github.com/chrisfactory/SignalR.Proximity/releases) · [Report a vulnerability](https://github.com/chrisfactory/SignalR.Proximity/security/advisories/new)
