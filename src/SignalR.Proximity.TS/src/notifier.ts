import type { HubConnection } from "@microsoft/signalr";
import { keyFor, ProximityContract, Signature } from "./contract";
import { interact, Scope } from "./interact";

/** Sends the methods of a contract to the participants it targets. */
export interface ProximityNotifier<TContract> {
    /** Everyone, this connection included. */
    toAll(): Sender<TContract>;
    /** Everyone, except these connections. */
    toAllExcept(...connectionIds: string[]): Sender<TContract>;
    /** Everyone, except this connection. */
    toOthers(): Sender<TContract>;
    toUsers(...userIds: string[]): Sender<TContract>;
    toGroups(...groups: string[]): Sender<TContract>;
    /** The members of a group, except these connections. */
    toGroupExcept(group: string, ...connectionIds: string[]): Sender<TContract>;
    /** The members of a group, except this connection. */
    toOthersInGroup(group: string): Sender<TContract>;
    toClients(...connectionIds: string[]): Sender<TContract>;
}

/** The methods of a contract, each returning a promise that ends once the server has processed the message. */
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

export function createNotifier<TContract>(connection: HubConnection, contract: ProximityContract<TContract>): ProximityNotifier<TContract> {
    const to = (scope: Scope) => Object.fromEntries(Object.entries<Signature>(contract.signatures).map(([name, signature]) =>
        [name, async (...args: unknown[]) => interact(connection, scope, keyFor(name, signature, args.length), args)]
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
