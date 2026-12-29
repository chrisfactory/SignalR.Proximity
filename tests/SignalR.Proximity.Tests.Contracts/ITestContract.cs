using SignalR.Proximity;

namespace Proximity.Tests.Contracts;

/// <summary>The contract shared by the .NET tests and the TypeScript interop client.</summary>
[ProximityTypeScriptCodeSync("../interop/src/generated/ITestContract.ts")]
public interface ITestContract
{
    void Text(string value);
    void TwoTexts(string first, string second);
}
