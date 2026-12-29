import type { HubConnection } from "@microsoft/signalr";
import { keyFor, ProximityContract, Signature } from "./contract";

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
    const to = (Request: string, Argument: string | null = null, Arguments: string[] | null = null) => {
        const methods = Object.entries<Signature>(contract.signatures).map(([name, signature]) => [name, async (...args: unknown[]) => {
            const request = { Scope: { Request, Argument, Arguments }, Argument: keyFor(name, signature, args.length), Arguments: null };
            await connection.invoke("Interact", request, args);
        }]);
        return Object.fromEntries(methods) as Sender<TContract>;
    };
    return {
        toAll: () => to("Notify.All"),
        toAllExcept: (...connectionIds) => to("Notify.All.Except", null, connectionIds),
        toOthers: () => to("Notify.Others"),
        toUsers: (...userIds) => to("Notify.Users", null, userIds),
        toGroups: (...groups) => to("Notify.Groups", null, groups),
        toGroupExcept: (group, ...connectionIds) => to("Notify.Group.Except", group, connectionIds),
        toOthersInGroup: group => to("Notify.Others.In.Group", group),
        toClients: (...connectionIds) => to("Notify.Clients", null, connectionIds),
    };
}
