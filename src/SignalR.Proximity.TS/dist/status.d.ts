import type { HubConnectionState } from "@microsoft/signalr";
export type ConnectionState = Exclude<`${HubConnectionState}`, "Disconnecting">;
/** The state of a connection, and those who follow it. They are called in the order of the changes. */
export declare class ConnectionStatus {
    private readonly _onError;
    private readonly _onConnected;
    private readonly _onStateChanged;
    private _state;
    private _calls;
    constructor(_onError: (error: unknown) => void);
    get state(): ConnectionState;
    change(state: ConnectionState): void;
    /** Ready to use, for the first time or again. */
    connected(): void;
    onConnected(callback: () => unknown): () => void;
    onStateChanged(callback: (state: ConnectionState) => unknown): () => void;
    private _call;
}
