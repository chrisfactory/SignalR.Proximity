import { HubConnectionState } from "@microsoft/signalr";
import type { HubLink } from "./link.js";

/** The groups of a connection. The server forgets them when the connection is cut: this joins them again once it is back. */
export class JoinedGroups {
    private readonly _names = new Set<string>();

    constructor(private readonly _link: HubLink) {
    }

    // All in the queue, so as not to overtake a notification sent before. Alone, so that the names change in the same order as on the server.
    join(groups: readonly string[]): Promise<void> {
        return this._link.enqueueAlone(async () => {
            await this._link.interact({ Request: "Client.Join.Groups", Arguments: groups });
            for (const name of groups) this._names.add(name);
        }, `The connection of ${this._link.contract} could not join its groups.`);
    }

    quit(groups: readonly string[]): Promise<void> {
        return this._link.enqueueAlone(() => {
            // First: a group that the application leaves during a cut must not come back.
            for (const name of groups) this._names.delete(name);
            return this._link.interact({ Request: "Client.Quit.Groups", Arguments: groups });
        }, `The connection of ${this._link.contract} could not quit its groups.`);
    }

    /** Quits no group: changes nothing, but the server only answers once it can reach the connection. Every version of the server knows it. */
    // Not in the queue: what waits there must not hold up the answer.
    askNothing(): Promise<void> {
        return this._link.interact({ Request: "Client.Quit.Groups", Arguments: [] });
    }

    /** For a connection that is back after a cut. One request per group: the server joins none when it refuses one. */
    joinAgain(): Promise<void> {
        return this._link.queue.sendAlone(async () => {
            await Promise.all([...this._names].map(async name => {
                try {
                    await this._link.interact({ Request: "Client.Join.Groups", Arguments: [name] });
                } catch (error) {
                    // Cut again: the next return joins it.
                    if (this._link.connection.state === HubConnectionState.Connected)
                        this._link.report(`The connection of ${this._link.contract} is back, but could not join the group '${name}' again.`, error);
                }
            }));
        }, true);
    }

    /** For a connection that starts anew: the application joins its groups itself. */
    forget(): void {
        this._names.clear();
    }
}
