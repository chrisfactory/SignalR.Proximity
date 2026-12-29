# SignalR.Proximity.TS.ContractGenerator

Writes the TypeScript of your [SignalR.Proximity](https://www.nuget.org/packages/SignalR.Proximity/) contracts at each build, for [@signalr-proximity/client](https://www.npmjs.com/package/@signalr-proximity/client).

Install it in the project of the contracts, and give each contract its file, relative to the C# file:
```csharp
using SignalR.Proximity;

[ProximityTypeScriptCodeSync("../my-app/src/IChat.ts")]
public interface IChat
{
    void Say(string from, string text);
}
```
The file contains the interface, the types it uses and one object to open the contract with: `endPoint.connect(chat)`. The build fails when a type has no translation or when the file cannot be written.

To check in a CI that the committed files are up to date, without writing them:
```bash
dotnet build -p:ProximityTypeScriptVerify=true
```

## More
[Documentation](https://github.com/chrisfactory/SignalR.Proximity#readme) · [Issues](https://github.com/chrisfactory/SignalR.Proximity/issues) · [Releases](https://github.com/chrisfactory/SignalR.Proximity/releases) · [Report a vulnerability](https://github.com/chrisfactory/SignalR.Proximity/security/advisories/new)
