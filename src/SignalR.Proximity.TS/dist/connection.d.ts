import type { HubConnection } from "@microsoft/signalr";
import { ProximityClient } from "./client";
import { ProximityContract } from "./contract";
import { ProximityNotifier } from "./notifier";
/** A connection bound to a contract. */
export declare class ProximityConnection<TContract extends object> {
    /** The connection of SignalR, for what this library does not cover. */
    readonly hubConnection: HubConnection;
    /** Sends messages. */
    readonly notifier: ProximityNotifier<TContract>;
    /** Receives messages. */
    readonly client: ProximityClient<TContract>;
    /** Obtained from ProximityEndPoint.connect. */
    constructor(
    /** The connection of SignalR, for what this library does not cover. */
    hubConnection: HubConnection, contract: ProximityContract<TContract>);
    /** The identifier given by the server, null when disconnected. */
    get connectionId(): string | null;
    start(): Promise<void>;
    stop(): Promise<void>;
}
