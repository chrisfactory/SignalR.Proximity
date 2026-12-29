import { HubConnection, IRetryPolicy } from "@microsoft/signalr";
import { ProximityClient } from "./client";
import { ProximityContract } from "./contract";
import { ProximityNotifier } from "./notifier";
/** A connection bound to a contract. */
export declare class ProximityConnection<TContract extends object> {
    /** The connection of SignalR, for what this library does not cover. */
    readonly hubConnection: HubConnection;
    private readonly _retryPolicy;
    /** Sends messages. */
    readonly notifier: ProximityNotifier<TContract>;
    /** Receives messages. */
    readonly client: ProximityClient<TContract>;
    private _starting?;
    /** Obtained from ProximityEndPoint.connect. */
    constructor(
    /** The connection of SignalR, for what this library does not cover. */
    hubConnection: HubConnection, contract: ProximityContract<TContract>, _retryPolicy: IRetryPolicy);
    /** The identifier given by the server, null when disconnected. */
    get connectionId(): string | null;
    /**
     * Connects, and tries again as the end point is told to. Fails once it gives up, or when stop() ends the attempts.
     */
    start(): Promise<void>;
    /** Disconnects, or ends the attempts to connect. */
    stop(): Promise<void>;
    private _startWithRetry;
}
