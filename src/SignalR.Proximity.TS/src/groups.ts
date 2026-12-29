import { HubConnection, HubConnectionState } from "@microsoft/signalr";
import { interact } from "./interact";

/** The groups of a connection. The server forgets them when the connection is cut: this joins them again once it is back. */
export class JoinedGroups {
    private readonly _names = new Set<string>();

    constructor(private readonly _connection: HubConnection, private readonly _onError: (error: unknown) => void) {
    }

    async join(groups: readonly string[]): Promise<void> {
        await interact(this._connection, { Request: "Client.Join.Groups", Arguments: groups });
        for (const name of groups) this._names.add(name);
    }

    async quit(groups: readonly string[]): Promise<void> {
        // First: a group that the application leaves during a cut must not come back.
        for (const name of groups) this._names.delete(name);
        await interact(this._connection, { Request: "Client.Quit.Groups", Arguments: groups });
    }

    /** For a connection that is back after a cut. One request per group: the server joins none when it refuses one. */
    async joinAgain(): Promise<void> {
        await Promise.all([...this._names].map(async name => {
            try {
                await interact(this._connection, { Request: "Client.Join.Groups", Arguments: [name] });
            } catch (error) {
                // Cut again: the next return joins it.
                if (this._connection.state === HubConnectionState.Connected)
                    this._onError(new Error(`The connection came back after a cut, but could not join the group '${name}' again. ${error}`));
            }
        }));
    }

    /** For a connection that starts anew: the application joins its groups itself. */
    forget(): void {
        this._names.clear();
    }
}
