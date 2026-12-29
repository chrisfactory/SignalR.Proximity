import { HubConnection, IRetryPolicy } from "@microsoft/signalr";
import { ProximityClient } from "./client.js";
import { ProximityContract } from "./contract.js";
import { Report } from "./log.js";
import { ProximityNotifier } from "./notifier.js";
import { ConnectionState } from "./status.js";
/** A connection bound to a contract. */
export declare class ProximityConnection<TContract extends object> {
    /** The connection of SignalR, for what this library does not cover. */
    readonly hubConnection: HubConnection;
    private readonly _retryPolicy;
    /** Sends messages. */
    readonly notifier: ProximityNotifier<TContract>;
    /** Receives messages. */
    readonly client: ProximityClient<TContract>;
    private readonly _status;
    private readonly _groups;
    private readonly _link;
    private _stopping?;
    private _starting?;
    /** Obtained from ProximityEndPoint.connect. */
    constructor(
    /** The connection of SignalR, for what this library does not cover. */
    hubConnection: HubConnection, contract: ProximityContract<TContract>, _retryPolicy: IRetryPolicy, report: Report);
    /** The identifier given by the server, null when disconnected. */
    get connectionId(): string | null;
    /** Connected means ready to use. */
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
     * Connects, and tries again as the end point is told to. Fails once it gives up, or when stop() ends the attempts.
     * The error goes to whoever awaits the result, or to the logger when nobody does.
     */
    start(): Promise<void>;
    /** Sends what is left, then disconnects. Gives up on what is left when nothing has left for five seconds. Also ends the attempts to connect. */
    stop(): Promise<void>;
    private _stop;
    private _startWithRetry;
    private _tryStart;
}
