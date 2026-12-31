import type { HubConnectionState } from "@microsoft/signalr";
import type { ConnectionRefusal } from "./refusal.js";

/** The states of a connection. Connected means ready to use. */
export type ConnectionState = Exclude<`${HubConnectionState}`, "Disconnecting">;

/** The state of a connection, and those who follow it. They are called in the order of the changes. */
export class ConnectionStatus {
    private readonly _onConnected = new Set<{ callback: () => unknown }>();
    private readonly _onStateChanged = new Set<{ callback: (state: ConnectionState) => unknown }>();
    private readonly _onRefused = new Set<{ callback: (refusal: ConnectionRefusal) => unknown }>();
    private _lastRefusal?: () => void;
    private _state: ConnectionState = "Disconnected";
    private _calls: Promise<void> = Promise.resolve();

    constructor(private readonly _onError: (error: unknown) => void) {
    }

    get state(): ConnectionState {
        return this._state;
    }

    change(state: ConnectionState): void {
        if (this._state === state) return;
        this._state = state;
        this._call(this._onStateChanged, state);
        if (state === "Disconnected") {
            this._lastRefusal?.();
            this._lastRefusal = undefined;
        }
    }

    /**
     * The server does not accept the connection.
     * @param isLast The attempts end: it is told once the connection is disconnected, so that the page may start it again at once.
     * @param otherwise Without any callback.
     */
    refused(refusal: ConnectionRefusal, isLast: boolean, otherwise: () => void): void {
        const tell = () => this._onRefused.size > 0 ? this._call(this._onRefused, refusal) : otherwise();
        if (isLast) this._lastRefusal = tell;
        else tell();
    }

    /** Ready to use, for the first time or again. */
    connected(): void {
        this.change("Connected");
        this._call(this._onConnected);
    }

    onConnected(callback: () => unknown): () => void {
        return subscribe(this._onConnected, callback);
    }

    onRefused(callback: (refusal: ConnectionRefusal) => unknown): () => void {
        return subscribe(this._onRefused, callback);
    }

    onStateChanged(callback: (state: ConnectionState) => unknown): () => void {
        return subscribe(this._onStateChanged, callback);
    }

    private _call<TArgs extends unknown[]>(subscriptions: Set<{ callback: (...args: TArgs) => unknown }>, ...args: TArgs): void {
        const called = [...subscriptions];
        this._calls = this._calls.then(() => {
            for (const subscription of called) {
                // Asynchronous so that a failure, now or later, stops neither the others nor the connection.
                if (subscriptions.has(subscription)) (async () => subscription.callback(...args))().catch(this._onError);
            }
        });
    }
}

function subscribe<TCallback>(subscriptions: Set<{ callback: TCallback }>, callback: TCallback): () => void {
    const subscription = { callback };
    subscriptions.add(subscription);
    return () => { subscriptions.delete(subscription); };
}
