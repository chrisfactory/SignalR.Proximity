import type { HubConnectionState } from "@microsoft/signalr";
import type { ConnectionRefusal } from "./refusal.js";
/** The states of a connection. Connected means ready to use. */
export type ConnectionState = Exclude<`${HubConnectionState}`, "Disconnecting">;
/** The state of a connection, and those who follow it. They are called in the order of the changes. */
export declare class ConnectionStatus {
    private readonly _onError;
    private readonly _onConnected;
    private readonly _onStateChanged;
    private readonly _onRefused;
    private _lastRefusal?;
    private _state;
    private _calls;
    constructor(_onError: (error: unknown) => void);
    get state(): ConnectionState;
    change(state: ConnectionState): void;
    /**
     * The server does not accept the connection.
     * @param isLast The attempts end: it is told once the connection is disconnected, so that the page may start it again at once.
     * @param otherwise Without any callback.
     */
    refused(refusal: ConnectionRefusal, isLast: boolean, otherwise: () => void): void;
    /** Ready to use, for the first time or again. */
    connected(): void;
    onConnected(callback: () => unknown): () => void;
    onRefused(callback: (refusal: ConnectionRefusal) => unknown): () => void;
    onStateChanged(callback: (state: ConnectionState) => unknown): () => void;
    private _call;
}
