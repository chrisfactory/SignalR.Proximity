using SignalR.Proximity;

namespace Contracts;

public enum Origin { Server, Program, Page }

public record Message(string FullText, Origin Origin);

[ProximityTypeScriptCodeSync("../page/IChat.ts")]
public interface IChat
{
    void Say(Message message);
}
