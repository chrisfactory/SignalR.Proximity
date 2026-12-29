import type { HubLink } from "./link.js";
/** The groups of a connection. The server forgets them when the connection is cut: this joins them again once it is back. */
export declare class JoinedGroups {
    private readonly _link;
    private readonly _names;
    constructor(_link: HubLink);
    join(groups: readonly string[]): Promise<void>;
    quit(groups: readonly string[]): Promise<void>;
    /** Quits no group: changes nothing, but the server only answers once it can reach the connection. Every version of the server knows it. */
    askNothing(): Promise<void>;
    /** For a connection that is back after a cut. One request per group: the server joins none when it refuses one. */
    joinAgain(): Promise<void>;
    /** For a connection that starts anew: the application joins its groups itself. */
    forget(): void;
}
