import type { HubConnectionState } from "@microsoft/signalr";

export type ConnectionState = Exclude<`${HubConnectionState}`, "Disconnecting">;

/** The state of a connection, and those who follow it. They are called in the order of the changes. */
export class ConnectionStatus {
    private readonly _onConnected = new Set<{ callback: () => unknown }>();
    private readonly _onStateChanged = new Set<{ callback: (state: ConnectionState) => unknown }>();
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
    }

    /** Ready to use, for the first time or again. */
    connected(): void {
        this.change("Connected");
        this._call(this._onConnected);
    }

    onConnected(callback: () => unknown): () => void {
        return subscribe(this._onConnected, callback);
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
