import type { HubConnection } from "@microsoft/signalr";
import { ProximityContract } from "./contract";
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
export declare function createNotifier<TContract>(connection: HubConnection, contract: ProximityContract<TContract>): ProximityNotifier<TContract>;
export {};
