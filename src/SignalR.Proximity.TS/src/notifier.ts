import { keyFor, ProximityContract, Signature } from "./contract.js";
import type { LatestCalls } from "./latest.js";
import type { HubLink, Scope } from "./link.js";

/** Chooses the participants who receive. */
export interface ProximityTargets<TSender> {
    /** Everyone, this connection included. */
    toAll(): TSender;
    /** Everyone, except these connections. */
    toAllExcept(...connectionIds: string[]): TSender;
    /** Everyone, except this connection. */
    toOthers(): TSender;
    /** These users, on all their connections. */
    toUsers(...userIds: string[]): TSender;
    /** The members of these groups. */
    toGroups(...groups: string[]): TSender;
    /** The members of a group, except these connections. */
    toGroupExcept(group: string, ...connectionIds: string[]): TSender;
    /** The members of a group, except this connection. */
    toOthersInGroup(group: string): TSender;
    /** These connections. */
    toClients(...connectionIds: string[]): TSender;
}

/** Sends the methods of a contract to the participants it targets. */
export interface ProximityNotifier<TContract> extends ProximityTargets<Sender<TContract>> {
    /**
     * For a state that changes often, such as a progress: sends no more than one call per delay, the latest. The first one leaves at once, and the last one always arrives.
     *
     * A call only replaces the one that waits on the same connection, for the same targets, with the same method and the same key. When the connection is cut, the latest
     * leaves once it is back. When the cut hides whether it had arrived, it leaves again: it may arrive twice, even after a message sent since. If the connection does not come back,
     * or is not started, the error goes to the logger. `stop()` sends what waits. What is sent to the same targets without `atMostEvery` does not overtake what waits: send the end of a progress so. Two methods that both have a delay keep no order between them.
     * @param delay The shortest time between two calls, in milliseconds.
     * @param key What the call is about, when the same method tells the state of several things: the file of a progress, for instance.
     */
    atMostEvery(delay: number, key?: string): ProximityTargets<LatestSender<TContract>>;
}

/** The methods of a contract. They return nothing to wait for: a call that is replaced has no result. Errors go to the logger. */
export type LatestSender<TContract> = Readonly<TContract>;

/**
 * The methods of a contract. Messages leave in the order of the calls, as they were at the time of the call.
 * Each returns a promise that ends once the server has processed the message. An error goes to whoever awaits it, or to the logger when nobody does.
 */
export type Sender<TContract> = { readonly [Method in keyof TContract]: Sending<TContract[Method]> };

// A mapped type only sees the last overload of a method: each one is named here, up to four.
type Sending<TMethod> =
    TMethod extends { (...a: infer A): void; (...b: infer B): void; (...c: infer C): void; (...d: infer D): void }
        ? { (...a: A): Promise<void>; (...b: B): Promise<void>; (...c: C): Promise<void>; (...d: D): Promise<void> }
    : TMethod extends { (...a: infer A): void; (...b: infer B): void; (...c: infer C): void }
        ? { (...a: A): Promise<void>; (...b: B): Promise<void>; (...c: C): Promise<void> }
    : TMethod extends { (...a: infer A): void; (...b: infer B): void }
        ? { (...a: A): Promise<void>; (...b: B): Promise<void> }
    : TMethod extends (...a: infer A) => void ? (...a: A) => Promise<void>
    : never;

export function createNotifier<TContract>(link: HubLink, latest: LatestCalls, contract: ProximityContract<TContract>): ProximityNotifier<TContract> {
    const problem = `A notification of ${link.contract} could not be sent.`;
    const methods = <TSender>(call: (name: string, signature: Signature, args: unknown[]) => unknown) => Object.fromEntries(
        Object.entries<Signature>(contract.signatures).map(([name, signature]) => [name, (...args: unknown[]) => call(name, signature, args)])) as TSender;
    const read = (scope: Scope, name: string, signature: Signature, args: unknown[]) => {
        const key = keyFor(name, signature, args.length);
        const sent = JSON.parse(JSON.stringify(args)); // what is changed after the call does not leave
        return { key, send: () => link.interact(scope, key, sent) };
    };
    return {
        ...targets(scope => methods<Sender<TContract>>((name, signature, args) => {
            const item = prepare(() => read(scope, name, signature, args).send);
            latest.sendWaiting(scope);
            return link.enqueue(item, problem);
        })),
        atMostEvery: (delay, key) => {
            // Beyond, a timer elapses at once.
            if (!(delay > 0 && delay < 2 ** 31)) throw new RangeError(`atMostEvery needs a positive number of milliseconds, up to 24 days: ${delay}.`);
            return targets(scope => methods<LatestSender<TContract>>((name, signature, args) => {
                try {
                    const call = read(scope, name, signature, args);
                    latest.add(scope, call.key, key, delay, call.send);
                } catch (error) {
                    link.report(problem, error);
                }
            }));
        },
    };
}

function targets<TSender>(to: (scope: Scope) => TSender): ProximityTargets<TSender> {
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
function prepare(item: () => () => Promise<void>): () => Promise<void> {
    try {
        return item();
    } catch (error) {
        return () => Promise.reject(error);
    }
}
