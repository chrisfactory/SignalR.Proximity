# @signalr-proximity/client

A strongly-typed SignalR client for the `SignalR.Proximity` ecosystem. This library enables seamless interoperability between TypeScript/React applications and .NET backends using the Proximity pattern (dynamic interface-based contracts).

## Features

*   **Strong Typing**: Use TypeScript interfaces to define your communication contracts.
*   **Dynamic Proxies**: Send messages using method calls on proxy objects (`proxy.Send(...)`), similar to the .NET client.
*   **Scope Support**: Target specific users, groups, or clients (`Notify.All`, `Notify.Others`, `Notify.Users`, etc.).
*   **.NET Interoperability**: Full support for mapping .NET method signatures (`Void Send(System.String)`), generated for you.
*   **Reconnection**: Built-in support for automatic reconnection.

## Installation

```bash
npm install @signalr-proximity/client
```

## Usage

### 1. Define your Contracts

Create TypeScript interfaces that mirror your C# contracts.

```typescript
// Matches ISchoolContract.cs
export interface ISchoolContract {
    Send(message: string, from: string): void;
}
```

### 1.1 Automate with Contract Generator (Recommended)

Instead of manually creating these files, use the `SignalR.Proximity.TS.ContractGenerator` NuGet package.

1.  Install the package in your **Contracts** project:
    ```
    PM> Install-Package SignalR.Proximity.TS.ContractGenerator
    ```
2.  Add the `[ProximityTypeScriptCodeSync]` attribute to your interface:
    ```csharp
    using SignalR.Proximity;

    [ProximityTypeScriptCodeSync("../../my-react-app/src/contracts.ISchoolContract.ts")]
    public interface ISchoolContract
    {
        void Send(string message, string from);
    }
    ```
3.  Build your .NET project. The TypeScript file (interface + signature map + path constant) will be generated automatically.

### 2. Configure the Connection

Use `ProximityBuilder` to setup the connection. You can use the fluent API to construct the endpoint URL and identifying information.

```typescript
import { ProximityBuilder } from '@signalr-proximity/client';
import { schoolPath } from './contracts.ISchoolContract';

const connection = new ProximityBuilder()
    .withBaseUrl("https://localhost:5011")    // The root URL of your server
    .withPath(schoolPath)                     // The specific hub path (often exported from your contract)
    .withUserName("JohnDoe")                  // Adds 'username' header and query string for auth
    .withAutomaticReconnect()
    .build();

await connection.start();
```

### 3. Usage: Sending Messages (Notifier)

To send messages, create a notifier proxy. 
**Crucial**: You must provide a "Signature Map" to match the .NET server's method keys.

```typescript
// Use generated signature maps!
import { schoolContractSignatures } from './contracts.ISchoolContract';

// Create a proxy
const proxy = connection.createNotifier<ISchoolContract>(schoolContractSignatures);

// Send a message (broadcast to All by default)
await proxy.Send("Hello World", "John");
```

#### Targeting Specific Users/Groups (Scopes)

You can specify a scope when creating the notifier.

```typescript
import { ScopeDefinition } from '@signalr-proximity/client';

// Send to specific users
const userScope: ScopeDefinition = { 
    Request: "Notify.Users", 
    Arguments: ["UserA", "UserB"] 
};

const userProxy = connection.createNotifier<ISchoolContract>(schoolSignatures, userScope);
await userProxy.Send("Secret Message", "John");

// Other scopes: "Notify.All", "Notify.Others", "Notify.Groups", "Notify.Client"
```

### 4. Usage: Receiving Messages (Client)

Implement the contract interface and attach it to the connection.

```typescript
class SchoolHandler implements ISchoolContract {
    Send(message: string, from: string): void {
        console.log(`Received from ${from}: ${message}`);
    }
}

// Attach the handler
const handler = new SchoolHandler();
connection.attachClient(handler, schoolContractSignatures);
```

To stop receiving, detach the same object:

```typescript
connection.detachClient(handler);
```

## Why Signature Maps?

`SignalR.Proximity` uses the .NET method signature (e.g., `Send(System.String,System.String)`) as the event key. Since TypeScript interfaces don't exist at runtime, you must explicitly provide this mapping so the client knows which event string to specific for `Send`. The **Contract Generator** automates this by exporting a `Signatures` constant for each contract.

An overloaded method has one signature per overload; when sending, the overload is chosen from the number of arguments.

## More
[Documentation](https://github.com/chrisfactory/SignalR.Proximity#readme) · [Issues](https://github.com/chrisfactory/SignalR.Proximity/issues) · [Releases](https://github.com/chrisfactory/SignalR.Proximity/releases) · [Report a vulnerability](https://github.com/chrisfactory/SignalR.Proximity/security/advisories/new)
