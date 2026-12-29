import { HubConnection } from "@microsoft/signalr";
/** The groups of a connection. The server forgets them when the connection is cut: this joins them again once it is back. */
export declare class JoinedGroups {
    private readonly _connection;
    private readonly _onError;
    private readonly _names;
    constructor(_connection: HubConnection, _onError: (error: unknown) => void);
    join(groups: readonly string[]): Promise<void>;
    quit(groups: readonly string[]): Promise<void>;
    /** For a connection that is back after a cut. One request per group: the server joins none when it refuses one. */
    joinAgain(): Promise<void>;
    /** For a connection that starts anew: the application joins its groups itself. */
    forget(): void;
}
