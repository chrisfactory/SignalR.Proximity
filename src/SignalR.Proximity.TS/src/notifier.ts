import { keyFor, ProximityContract, Signature } from "./contract.js";
import type { HubLink, Scope } from "./link.js";

/** Sends the methods of a contract to the participants it targets. */
export interface ProximityNotifier<TContract> {
    /** Everyone, this connection included. */
    toAll(): Sender<TContract>;
    /** Everyone, except these connections. */
    toAllExcept(...connectionIds: string[]): Sender<TContract>;
    /** Everyone, except this connection. */
    toOthers(): Sender<TContract>;
    /** These users, on all their connections. */
    toUsers(...userIds: string[]): Sender<TContract>;
    /** The members of these groups. */
    toGroups(...groups: string[]): Sender<TContract>;
    /** The members of a group, except these connections. */
    toGroupExcept(group: string, ...connectionIds: string[]): Sender<TContract>;
    /** The members of a group, except this connection. */
    toOthersInGroup(group: string): Sender<TContract>;
    /** These connections. */
    toClients(...connectionIds: string[]): Sender<TContract>;
}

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

export function createNotifier<TContract>(link: HubLink, contract: ProximityContract<TContract>): ProximityNotifier<TContract> {
    const to = (scope: Scope) => Object.fromEntries(Object.entries<Signature>(contract.signatures).map(([name, signature]) =>
        [name, (...args: unknown[]) => link.enqueue(prepare(() => {
            const key = keyFor(name, signature, args.length);
            const sent = JSON.parse(JSON.stringify(args)); // what is changed after the call does not leave
            return () => link.interact(scope, key, sent);
        }), `A notification of ${link.contract} could not be sent.`)]
    )) as Sender<TContract>;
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
