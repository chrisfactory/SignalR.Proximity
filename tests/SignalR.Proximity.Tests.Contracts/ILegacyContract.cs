using SignalR.Proximity;

namespace Proximity.Tests.Contracts;

/// <summary>A contract that chose another JSON form.</summary>
[ProximityJson(Naming = ProximityJsonNaming.Unchanged, Enums = ProximityJsonEnums.Number)]
[ProximityTypeScriptCodeSync("../interop/src/generated/ILegacyContract.ts")]
public interface ILegacyContract
{
    void Move(Step step);
}
