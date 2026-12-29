import { ProximityClient } from "./client";
import { createNotifier } from "./notifier";
/** A connection bound to a contract. */
export class ProximityConnection {
    /** Obtained from ProximityEndPoint.connect. */
    constructor(
    /** The connection of SignalR, for what this library does not cover. */
    hubConnection, contract) {
        this.hubConnection = hubConnection;
        this.notifier = createNotifier(hubConnection, contract);
        this.client = new ProximityClient(hubConnection, contract);
    }
    /** The identifier given by the server, null when disconnected. */
    get connectionId() {
        return this.hubConnection.connectionId;
    }
    start() {
        return this.hubConnection.start();
    }
    stop() {
        return this.hubConnection.stop();
    }
}
