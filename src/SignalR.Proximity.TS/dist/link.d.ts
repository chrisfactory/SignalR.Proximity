import type { HubConnection } from "@microsoft/signalr";
import type { SendQueue } from "./queue.js";
import { Report } from "./log.js";
/** Whom a request is about. */
export interface Scope {
    readonly Request: string;
    readonly Argument?: string;
    readonly Arguments?: readonly string[];
}
/** Talks to the hub of a contract. */
export declare class HubLink {
    readonly connection: HubConnection;
    readonly contract: string;
    readonly queue: SendQueue;
    readonly report: Report;
    constructor(connection: HubConnection, contract: string, queue: SendQueue, report: Report);
    /** The only method of every hub: sends a message of a contract, or changes the groups of the connection. */
    interact(scope: Scope, key?: string | null, args?: readonly unknown[]): Promise<void>;
    /** Runs in the queue. The error goes to whoever awaits the result, or to the logger. */
    enqueue(item: () => Promise<void>, problem: string): Promise<void>;
    /** The same, once the previous items are over and before the next ones start. */
    enqueueAlone(item: () => Promise<void>, problem: string): Promise<void>;
}
