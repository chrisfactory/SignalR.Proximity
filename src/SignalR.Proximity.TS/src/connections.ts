import type { ProximityContract } from "./contract.js";

/** A connection of a client to a hub. */
export interface ProximityConnectionInfo {
    connectionId: string;
    /** Null when the connection has no user. */
    user: string | null;
    /** The `path` of its contract. */
    contract: string;
    /** When it was opened: `new Date(connectedAt)`. */
    connectedAt: string;
    groups: string[];
    /** WebSockets, ServerSentEvents or LongPolling. */
    transport: string | null;
}

/**
 * A contract like the others, about the connections themselves. Its hub does what it is asked instead of passing it on:
 * `connection.notifier.toUsers("ada").Disconnect()`. The target is made of users, of groups, or of everyone.
 * It only accepts who the server authorizes, and the connections to it are never cut.
 */
export interface ProximityConnections {
    /** Asks the hub to cut the connections of the target, on every contract. They come back by themselves, if the hub still accepts them. */
    Disconnect(): void;
    /** The same, on these contracts only: `Disconnect([ordersContract.path])`. */
    Disconnect(contracts: string[]): void;
    /** Asks the hub which connections the target has, on every contract. The answer is `Listed`. */
    List(): void;
    /** The same, on these contracts only. */
    List(contracts: string[]): void;
    /** Answers `List`, only to the participant that asked: the open connections, the oldest first. */
    Listed(connections: ProximityConnectionInfo[]): void;
    /** Tells every participant that connections have been cut, whoever asked for it. */
    Disconnected(connections: ProximityConnectionInfo[]): void;
}

/** The object of the contract, for `endPoint.connect`. */
export const connectionsContract: ProximityContract<ProximityConnections> = {
    path: "signalr.proximity.iproximityconnections",
    signatures: {
        Disconnect: [{ key: "Void Disconnect()", args: 0 }, { key: "Void Disconnect(System.String[])", args: 1 }],
        List: [{ key: "Void List()", args: 0 }, { key: "Void List(System.String[])", args: 1 }],
        Listed: "Void Listed(SignalR.Proximity.ProximityConnectionInfo[])",
        Disconnected: "Void Disconnected(SignalR.Proximity.ProximityConnectionInfo[])",
    },
};
