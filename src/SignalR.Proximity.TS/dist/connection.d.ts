import { HubConnection } from "@microsoft/signalr";
import { ProximityClient } from "./client.js";
import { ProximityContract } from "./contract.js";
import { Report } from "./log.js";
import { ProximityNotifier } from "./notifier.js";
import { ConnectionRefusal } from "./refusal.js";
import { Retries } from "./retry.js";
import { ConnectionState } from "./status.js";
/** A connection bound to a contract. */
export declare class ProximityConnection<TContract extends object> {
    /** The connection of SignalR, for what this library does not cover. */
    readonly hubConnection: HubConnection;
    private readonly _retries;
    /** Sends messages. */
    readonly notifier: ProximityNotifier<TContract>;
    /** Receives messages. */
    readonly client: ProximityClient<TContract>;
    private readonly _status;
    private readonly _groups;
    private readonly _link;
    private readonly _latest;
    private _stopping?;
    /** The attempts made here, at a start or when a return after a cut is not over: they end once the server can reach the connection. */
    private _attempts?;
    /** Obtained from ProximityEndPoint.connect. */
    constructor(
    /** The connection of SignalR, for what this library does not cover. */
    hubConnection: HubConnection, contract: ProximityContract<TContract>, _retries: Retries, report: Report);
    /** The identifier given by the server, null when disconnected. */
    get connectionId(): string | null;
    /** Connected means ready to use: the server can reach the connection, and its groups are joined again. */
    get state(): ConnectionState;
    /**
     * Calls back each time the connection is ready to use: the first time, then after each cut. What was sent meanwhile is lost:
     * this is the time to read it again. An error of the callback is logged.
     * @returns A function that ends the subscription.
     */
    onConnected(callback: () => unknown): () => void;
    /**
     * Calls back with the new state each time it changes. An error of the callback is logged.
     * @returns A function that ends the subscription.
     */
    onStateChanged(callback: (state: ConnectionState) => unknown): () => void;
    /**
     * Calls back when the server answers that it does not accept the connection: at a start, or when it comes back after a cut.
     * With keepConnected() the attempts then end, and start() starts anew. Without any callback, a refusal after a cut is logged.
     * @returns A function that ends the subscription.
     */
    onRefused(callback: (refusal: ConnectionRefusal) => unknown): () => void;
    /**
     * Connects, and tries again as the end point is told to, until the server can reach the connection.
     * Fails once it gives up, or when stop() ends the attempts.
     * The error goes to whoever awaits the result, or to the logger when nobody does.
     * While the connection comes back after a cut, it fails: onConnected tells when the connection is ready again.
     */
    start(): Promise<void>;
    /** Sends what is left, then disconnects. Gives up on what is left when nothing has left for five seconds. Also ends the attempts to connect. */
    stop(): Promise<void>;
    private _stop;
    /** @param isOpen SignalR has already opened the connection again: the first attempt starts from there. */
    private _attempt;
    private _run;
    private _tryUntilReady;
    /**
     * Waits until the server can reach the connection, then joins its groups again.
     * SignalR says "connected" a little before: a message sent meanwhile is lost without any error.
     */
    private _reach;
}
