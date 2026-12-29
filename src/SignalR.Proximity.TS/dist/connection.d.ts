import { HubConnection, IRetryPolicy } from "@microsoft/signalr";
import { ProximityClient } from "./client";
import { ProximityContract } from "./contract";
import { ProximityNotifier } from "./notifier";
import { ConnectionState } from "./status";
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
    private _starting?;
    /** Obtained from ProximityEndPoint.connect. */
    constructor(
    /** The connection of SignalR, for what this library does not cover. */
    hubConnection: HubConnection, contract: ProximityContract<TContract>, _retryPolicy: IRetryPolicy);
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
     */
    start(): Promise<void>;
    /** Disconnects, or ends the attempts to connect. */
    stop(): Promise<void>;
    private _startWithRetry;
    private _tryStart;
}
