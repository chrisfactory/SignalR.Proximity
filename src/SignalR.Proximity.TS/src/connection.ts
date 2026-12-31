import { HubConnection, HubConnectionState, TimeoutError } from "@microsoft/signalr";
import { ProximityClient } from "./client.js";
import { ProximityContract } from "./contract.js";
import { JoinedGroups } from "./groups.js";
import { LatestCalls } from "./latest.js";
import { HubLink } from "./link.js";
import { Report, Reported } from "./log.js";
import { createNotifier, ProximityNotifier } from "./notifier.js";
import { SendQueue } from "./queue.js";
import { ConnectionRefusal } from "./refusal.js";
import { Retries, unlessAborted, wait, within } from "./retry.js";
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
    private readonly _latest: LatestCalls;
    private _stopping?: Promise<void>;
    /** The attempts made here, at a start or when a return after a cut is not over: they end once the server can reach the connection. */
    private _attempts?: { result: Promise<void>; cancellation: AbortController; running: boolean };

    /** Obtained from ProximityEndPoint.connect. */
    constructor(
        /** The connection of SignalR, for what this library does not cover. */
        readonly hubConnection: HubConnection,
        contract: ProximityContract<TContract>,
        private readonly _retries: Retries,
        report: Report
    ) {
        this._link = new HubLink(hubConnection, contract.path, new SendQueue(), report);
        this._groups = new JoinedGroups(this._link);
        this._latest = new LatestCalls(this._link, this._status);
        this.notifier = createNotifier(this._link, this._latest, contract);
        this.client = new ProximityClient(hubConnection, contract, this._groups, report);
        _retries.onProblem = (message, error) => report(`${message}: ${contract.path}.`, error);
        _retries.onRefused = (refusal, isStart, isLast) => this._status.refused(refusal, isLast, () => {
            // Whoever starts the connection has the error.
            if (!isStart) report(`The server refuses the connection of ${contract.path}.`, refusal.error);
        });
        // During the attempts made here, their result tells what happens.
        hubConnection.onreconnecting(() => { if (!this._attempts?.running) this._status.change("Reconnecting"); });
        hubConnection.onreconnected(() => {
            // SignalR has brought the connection back: this attempt is not over yet.
            // Giving up is told by the state, as when SignalR gives up itself.
            if (!this._attempts && !this._stopping) this._attempt("Reconnecting", true).catch(() => { });
        });
        hubConnection.onclose(() => {
            if (this._attempts?.running) return;
            // The hub failed just after it accepted the connection: SignalR gives up, although nobody asked for it.
            if (this._retries.isReturning && !this._attempts && !this._stopping) this._attempt("Reconnecting").catch(() => { });
            else this._status.change("Disconnected");
        });
    }

    /** The identifier given by the server, null when disconnected. */
    get connectionId(): string | null {
        return this.hubConnection.connectionId;
    }

    /** Connected means ready to use: the server can reach the connection, and its groups are joined again. */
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
     * Calls back when the server answers that it does not accept the connection: at a start, or when it comes back after a cut.
     * With keepConnected() the attempts then end, and start() starts anew. Without any callback, a refusal after a cut is logged.
     * @returns A function that ends the subscription.
     */
    onRefused(callback: (refusal: ConnectionRefusal) => unknown): () => void {
        return this._status.onRefused(callback);
    }

    /**
     * Connects, and tries again as the end point is told to, until the server can reach the connection.
     * Fails once it gives up, or when stop() ends the attempts.
     * The error goes to whoever awaits the result, or to the logger when nobody does.
     * While the connection comes back after a cut, it fails: onConnected tells when the connection is ready again.
     */
    start(): Promise<void> {
        if (this._attempts) return this._attempts.result;
        if (!this._stopping) {
            if (this.hubConnection.state === HubConnectionState.Connected) return Promise.resolve();
            // Coming back or closing: SignalR explains it.
            if (this.hubConnection.state !== HubConnectionState.Disconnected) return this.hubConnection.start();
        }
        return this._attempt("Connecting");
    }

    /** Sends what is left, then disconnects. Gives up on what is left when nothing has left for five seconds. Also ends the attempts to connect. */
    stop(): Promise<void> {
        this._retries.isReturning = false;
        this._attempts?.cancellation.abort(new Error("The connection was stopped while it was starting."));
        this._attempts = undefined;
        this._stopping ??= this._stop().finally(() => this._stopping = undefined);
        return this._stopping;
    }

    private async _stop(): Promise<void> {
        this._latest.sendAll();
        await this._link.queue.flush(flushPatience);
        await this.hubConnection.stop();
    }

    /** @param isOpen SignalR has already opened the connection again: the first attempt starts from there. */
    private _attempt(state: "Connecting" | "Reconnecting", isOpen = false): Promise<void> {
        const attempts = { result: Promise.resolve(), cancellation: new AbortController(), running: false };
        this._attempts = attempts;
        attempts.result = Reported.of(this._run(attempts, state, isOpen, this._stopping), `The connection of ${this._link.contract} could not start.`, this._link.report);
        return attempts.result;
    }

    private async _run(attempts: { cancellation: AbortController; running: boolean }, state: "Connecting" | "Reconnecting", isOpen: boolean, stopping: Promise<void> | undefined): Promise<void> {
        const stopped = attempts.cancellation.signal;
        await stopping?.catch(() => { }); // whoever stopped the connection has this error
        try {
            stopped.throwIfAborted();
            attempts.running = true;
            this._retries.paused = true;
            this._retries.isReturning = false;
            if (state === "Connecting") {
                this._retries.begin();
                this._groups.forget();
            }
            this._status.change(state);
            await this._tryUntilReady(state === "Reconnecting", isOpen, stopped);
            stopped.throwIfAborted(); // stopped just as the answer came
        } catch (error) {
            // Before telling it: the application may start again at once. Another start may already have replaced this one.
            if (!stopped.aborted) this._attempts = undefined;
            if (!this._attempts) this._status.change("Disconnected");
            throw error;
        }
        this._attempts = undefined;
        this._retries.paused = false;
        this._retries.connected();
        this._status.connected();
    }

    private async _tryUntilReady(isBack: boolean, isOpen: boolean, stopped: AbortSignal): Promise<void> {
        const start = Date.now();
        for (let previousRetryCount = 0; ; previousRetryCount++) {
            try {
                if (!isOpen) await this.hubConnection.start();
                isOpen = true;
                stopped.throwIfAborted();
                await unlessAborted(this._reach(isBack || previousRetryCount > 0), stopped);
                return;
            } catch (error) {
                // What is left still has to be sent: stop() closes the connection.
                stopped.throwIfAborted();
                if (isOpen) this._retries.notOpened(error);
                isOpen = false;
                await this.hubConnection.stop().catch(() => { });
                stopped.throwIfAborted();
                const delay = this._retries.next({ previousRetryCount, elapsedMilliseconds: Date.now() - start, retryReason: error as Error }, !isBack);
                if (delay === null) throw error;
                await wait(delay, stopped);
            }
        }
    }

    /**
     * Waits until the server can reach the connection, then joins its groups again.
     * SignalR says "connected" a little before: a message sent meanwhile is lost without any error.
     */
    private async _reach(joinAgain: boolean): Promise<void> {
        try {
            await within(this.hubConnection.serverTimeoutInMilliseconds, this._groups.askNothing(), "The server accepted the connection, but did not answer in time.");
        } catch (error) {
            // A hub that refuses the call has answered too.
            if (error instanceof TimeoutError || this.hubConnection.state !== HubConnectionState.Connected) throw error;
        }
        if (joinAgain) await this._groups.joinAgain();
        if (this.hubConnection.state !== HubConnectionState.Connected) throw new Error("The connection was lost before the server could reach it.");
    }
}
