import type { HubConnection } from "@microsoft/signalr";
import { ProximityClient } from "./client";
import { ProximityContract } from "./contract";
import { createNotifier, ProximityNotifier } from "./notifier";

/** A connection bound to a contract. */
export class ProximityConnection<TContract extends object> {
    /** Sends messages. */
    readonly notifier: ProximityNotifier<TContract>;
    /** Receives messages. */
    readonly client: ProximityClient<TContract>;

    /** Obtained from ProximityEndPoint.connect. */
    constructor(
        /** The connection of SignalR, for what this library does not cover. */
        readonly hubConnection: HubConnection,
        contract: ProximityContract<TContract>
    ) {
        this.notifier = createNotifier(hubConnection, contract);
        this.client = new ProximityClient(hubConnection, contract);
    }

    /** The identifier given by the server, null when disconnected. */
    get connectionId(): string | null {
        return this.hubConnection.connectionId;
    }

    start(): Promise<void> {
        return this.hubConnection.start();
    }

    stop(): Promise<void> {
        return this.hubConnection.stop();
    }
}
