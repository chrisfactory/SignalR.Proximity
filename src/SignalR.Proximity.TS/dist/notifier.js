import { keyFor } from "./contract.js";
export function createNotifier(link, contract) {
    const to = (scope) => Object.fromEntries(Object.entries(contract.signatures).map(([name, signature]) => [name, (...args) => link.enqueue(prepare(() => {
            const key = keyFor(name, signature, args.length);
            const sent = JSON.parse(JSON.stringify(args)); // what is changed after the call does not leave
            return () => link.interact(scope, key, sent);
        }), `A notification of ${link.contract} could not be sent.`)]));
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
/** Prepares an item now. Its error is the one of the item. */
function prepare(item) {
    try {
        return item();
    }
    catch (error) {
        return () => Promise.reject(error);
    }
}
