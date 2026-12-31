import { keyFor } from "./contract.js";
export function createNotifier(link, latest, contract) {
    const problem = `A notification of ${link.contract} could not be sent.`;
    const methods = (call) => Object.fromEntries(Object.entries(contract.signatures).map(([name, signature]) => [name, (...args) => call(name, signature, args)]));
    const read = (scope, name, signature, args) => {
        const key = keyFor(name, signature, args.length);
        const sent = JSON.parse(JSON.stringify(args)); // what is changed after the call does not leave
        return { key, send: () => link.interact(scope, key, sent) };
    };
    return {
        ...targets(scope => methods((name, signature, args) => {
            const item = prepare(() => read(scope, name, signature, args).send);
            latest.sendWaiting(scope);
            return link.enqueue(item, problem);
        })),
        atMostEvery: (delay, key) => {
            // Beyond, a timer elapses at once.
            if (!(delay > 0 && delay < 2 ** 31))
                throw new RangeError(`atMostEvery needs a positive number of milliseconds, up to 24 days: ${delay}.`);
            return targets(scope => methods((name, signature, args) => {
                try {
                    const call = read(scope, name, signature, args);
                    latest.add(scope, call.key, key, delay, call.send);
                }
                catch (error) {
                    link.report(problem, error);
                }
            }));
        },
    };
}
function targets(to) {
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
