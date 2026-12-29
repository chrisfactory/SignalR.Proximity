import { keyFor } from "./contract";
import { interact } from "./interact";
export function createNotifier(connection, contract) {
    const to = (scope) => Object.fromEntries(Object.entries(contract.signatures).map(([name, signature]) => [name, async (...args) => interact(connection, scope, keyFor(name, signature, args.length), args)]));
    return {
        toAll: () => to({ Request: "Notify.All" }),
        toAllExcept: (...connectionIds) => to({ Request: "Notify.All.Except", Arguments: connectionIds }),
        toOthers: () => to({ Request: "Notify.Others" }),
        toUsers: (...userIds) => to({ Request: "Notify.Users", Arguments: userIds }),
        toGroups: (...groups) => to({ Request: "Notify.Groups", Arguments: groups }),
        toGroupExcept: (group, ...connectionIds) => to({ Request: "Notify.Group.Except", Argument: group, Arguments: connectionIds }),
        toOthersInGroup: group => to({ Request: "Notify.Others.In.Group", Argument: group }),
        toClients: (...connectionIds) => to({ Request: "Notify.Clients", Arguments: connectionIds }),
    };
}
