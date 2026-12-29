import { HubConnection, HubConnectionState, IRetryPolicy } from "@microsoft/signalr";
import { ProximityClient } from "./client.js";
import { ProximityContract } from "./contract.js";
import { JoinedGroups } from "./groups.js";
import { HubLink } from "./link.js";
import { Report, Reported } from "./log.js";
import { createNotifier, ProximityNotifier } from "./notifier.js";
import { SendQueue } from "./queue.js";
import { wait } from "./retry.js";
import { ConnectionState, ConnectionStatus } from "./status.js";

/** How long stop() waits when nothing leaves any more, in milliseconds. */
const flushPatience = 5000;

/** A connection bound to a contract. */
export class ProximityConnection<TContract extends object> {
    /** Sends messages. */
    readonly notifier: ProximityNotifier<TContract>;
    /** Receives messages. */
    readonly client: ProximityClient<TContract>;
    private readonly _status = new ConnectionStatus(error => this._link.report(`A subscriber of the connection of ${this._link.contract} failed.`, error));
    private readonly _groups: JoinedGroups;
    private readonly _link: HubLink;
    private _stopping?: Promise<void>;
    private _starting?: { result: Promise<void>; cancellation: AbortController };

    /** Obtained from ProximityEndPoint.connect. */
    constructor(
        /** The connection of SignalR, for what this library does not cover. */
        readonly hubConnection: HubConnection,
        contract: ProximityContract<TContract>,
        private readonly _retryPolicy: IRetryPolicy,
        report: Report
    ) {
        this._link = new HubLink(hubConnection, contract.path, new SendQueue(), report);
        this._groups = new JoinedGroups(this._link);
        this.notifier = createNotifier(this._link, contract);
        this.client = new ProximityClient(hubConnection, contract, this._groups);
        hubConnection.onreconnecting(() => this._status.change("Reconnecting"));
        hubConnection.onreconnected(async () => {
            await this._groups.joinAgain();
            // Cut again meanwhile: the next return tells it.
            if (hubConnection.state === HubConnectionState.Connected) this._status.connected();
        });
        hubConnection.onclose(() => this._status.change("Disconnected"));
    }

    /** The identifier given by the server, null when disconnected. */
    get connectionId(): string | null {
        return this.hubConnection.connectionId;
    }

    /** Connected means ready to use. */
    get state(): ConnectionState {
        return this._status.state;
    }

    /**
     * Calls back each time the connection is ready to use: the first time, then after each cut. What was sent meanwhile is lost:
     * this is the time to read it again. An error of the callback is logged.
     * @returns A function that ends the subscription.
     */
    onConnected(callback: () => unknown): () => void {
        return this._status.onConnected(callback);
    }

    /**
     * Calls back with the new state each time it changes. An error of the callback is logged.
     * @returns A function that ends the subscription.
     */
    onStateChanged(callback: (state: ConnectionState) => unknown): () => void {
        return this._status.onStateChanged(callback);
    }

    /**
     * Connects, and tries again as the end point is told to. Fails once it gives up, or when stop() ends the attempts.
     * The error goes to whoever awaits the result, or to the logger when nobody does.
     */
    start(): Promise<void> {
        if (this._starting) return this._starting.result;
        if (!this._stopping) {
            if (this.hubConnection.state === HubConnectionState.Connected) return Promise.resolve();
            // Coming back or closing: SignalR explains it.
            if (this.hubConnection.state !== HubConnectionState.Disconnected) return this.hubConnection.start();
        }
        const cancellation = new AbortController();
        const starting = this._startWithRetry(cancellation.signal, this._stopping);
        const result = Reported.of(starting, `The connection of ${this._link.contract} could not start.`, this._link.report);
        this._starting = { result, cancellation };
        return result;
    }

    /** Sends what is left, then disconnects. Gives up on what is left when nothing has left for five seconds. Also ends the attempts to connect. */
    stop(): Promise<void> {
        this._starting?.cancellation.abort(new Error("The connection was stopped while it was starting."));
        this._starting = undefined;
        this._stopping ??= this._stop().finally(() => this._stopping = undefined);
        return this._stopping;
    }

    private async _stop(): Promise<void> {
        await this._link.queue.flush(flushPatience);
        await this.hubConnection.stop();
    }

    private async _startWithRetry(stopped: AbortSignal, stopping: Promise<void> | undefined): Promise<void> {
        await stopping?.catch(() => { }); // whoever stopped the connection has this error
        const start = Date.now();
        try {
            stopped.throwIfAborted();
            this._groups.forget();
            this._status.change("Connecting");
            for (let previousRetryCount = 0; !await this._tryStart(previousRetryCount, start, stopped); previousRetryCount++);
            stopped.throwIfAborted();
        } catch (error) {
            // Before telling it: the application may start again at once. Another start may already have replaced this one.
            if (!stopped.aborted) this._starting = undefined;
            if (!this._starting) this._status.change("Disconnected");
            throw error;
        }
        this._starting = undefined;
        this._status.connected();
    }

    private async _tryStart(previousRetryCount: number, start: number, stopped: AbortSignal): Promise<boolean> {
        try {
            await this.hubConnection.start();
            return true;
        } catch (error) {
            stopped.throwIfAborted();
            const delay = this._retryPolicy.nextRetryDelayInMilliseconds({ previousRetryCount, elapsedMilliseconds: Date.now() - start, retryReason: error as Error });
            if (delay === null) throw error;
            await wait(delay, stopped);
            return false;
        }
    }
}
