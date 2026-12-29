import { HubConnectionState } from "@microsoft/signalr";
import { ProximityClient } from "./client";
import { createNotifier } from "./notifier";
import { wait } from "./retry";
/** A connection bound to a contract. */
export class ProximityConnection {
    /** Obtained from ProximityEndPoint.connect. */
    constructor(
    /** The connection of SignalR, for what this library does not cover. */
    hubConnection, contract, _retryPolicy) {
        this.hubConnection = hubConnection;
        this._retryPolicy = _retryPolicy;
        this.notifier = createNotifier(hubConnection, contract);
        this.client = new ProximityClient(hubConnection, contract);
    }
    /** The identifier given by the server, null when disconnected. */
    get connectionId() {
        return this.hubConnection.connectionId;
    }
    /**
     * Connects, and tries again as the end point is told to. Fails once it gives up, or when stop() ends the attempts.
     */
    start() {
        if (this._starting)
            return this._starting.result;
        if (this.hubConnection.state === HubConnectionState.Connected)
            return Promise.resolve();
        // Coming back or stopping: SignalR explains it.
        if (this.hubConnection.state !== HubConnectionState.Disconnected)
            return this.hubConnection.start();
        const cancellation = new AbortController();
        const result = this._startWithRetry(cancellation.signal).finally(() => this._starting = undefined);
        this._starting = { result, cancellation };
        return result;
    }
    /** Disconnects, or ends the attempts to connect. */
    async stop() {
        this._starting?.cancellation.abort(new Error("The connection was stopped while it was starting."));
        await this.hubConnection.stop();
    }
    async _startWithRetry(stopped) {
        const start = Date.now();
        for (let previousRetryCount = 0;; previousRetryCount++) {
            try {
                await this.hubConnection.start();
                return;
            }
            catch (error) {
                stopped.throwIfAborted();
                const delay = this._retryPolicy.nextRetryDelayInMilliseconds({ previousRetryCount, elapsedMilliseconds: Date.now() - start, retryReason: error });
                if (delay === null)
                    throw error;
                await wait(delay, stopped);
            }
        }
    }
}
