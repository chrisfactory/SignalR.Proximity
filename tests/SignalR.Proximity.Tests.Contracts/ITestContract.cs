using SignalR.Proximity;

namespace Proximity.Tests.Contracts;

public interface IInheritedContract
{
    void Inherited(string value);
}

/// <summary>The contract shared by the .NET tests and the TypeScript interop client.</summary>
[ProximityTypeScriptCodeSync("../interop/src/generated/ITestContract.ts")]
public interface ITestContract : IInheritedContract
{
    void Text(string value);
    void TwoTexts(string first, string second);
    void Numbers(int count, bool done, double ratio);
    void Lists(List<string> names, int[] values, int? optional);
    void Move(Step step);
    void All(Everything value, Card? card);
    void Over(string value);
    void Over(string value, int count);
}
