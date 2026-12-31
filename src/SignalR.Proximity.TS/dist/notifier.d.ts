import { ProximityContract } from "./contract.js";
import type { HubLink } from "./link.js";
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
export type Sender<TContract> = {
    readonly [Method in keyof TContract]: Sending<TContract[Method]>;
};
type Sending<TMethod> = TMethod extends {
    (...a: infer A): void;
    (...b: infer B): void;
    (...c: infer C): void;
    (...d: infer D): void;
} ? {
    (...a: A): Promise<void>;
    (...b: B): Promise<void>;
    (...c: C): Promise<void>;
    (...d: D): Promise<void>;
} : TMethod extends {
    (...a: infer A): void;
    (...b: infer B): void;
    (...c: infer C): void;
} ? {
    (...a: A): Promise<void>;
    (...b: B): Promise<void>;
    (...c: C): Promise<void>;
} : TMethod extends {
    (...a: infer A): void;
    (...b: infer B): void;
} ? {
    (...a: A): Promise<void>;
    (...b: B): Promise<void>;
} : TMethod extends (...a: infer A) => void ? (...a: A) => Promise<void> : never;
export declare function createNotifier<TContract>(link: HubLink, contract: ProximityContract<TContract>): ProximityNotifier<TContract>;
export {};
