import type { ProximityContract } from "./contract.js";

/** A connection of a client to a hub. */
export interface ProximityConnectionInfo {
    connectionId: string;
    /** The identifier that SignalR gave to the user, null when the connection has none. */
    userIdentifier: string | null;
    /** The `path` of its contract. */
    contract: string;
    /** When it was opened: `new Date(connectedAt)`. */
    connectedAt: string;
    groups: string[];
    /** WebSockets, ServerSentEvents or LongPolling. */
    transport: string | null;
}

/**
 * A contract like the others, to see the connections of the clients: `connection.notifier.toAll().List()`.
 * The target is made of users, of groups, of clients (`connectionId`), or of everyone. Its hub only accepts who the server authorizes.
 */
export interface ProximityMonitoring {
    /** Asks the hub which connections the target has, on every contract. The answer is `Listed`. */
    List(): void;
    /** The same, on these contracts only: `List([orders.path])`. */
    List(contracts: string[]): void;
    /** Answers `List`, only to the participant that asked: the open connections, the oldest first. What the methods below tell afterwards completes it. */
    Listed(connections: ProximityConnectionInfo[]): void;
    /** Tells every participant that a client has connected. It has joined no group yet. */
    Connected(connection: ProximityConnectionInfo): void;
    /** Tells every participant that a connection has ended, and whether it was cut through `ProximityManagement`. */
    Disconnected(connection: ProximityConnectionInfo, requested: boolean): void;
}

/**
 * A contract like the others, to act on the connections: `connection.notifier.toUsers("ada").Disconnect()`.
 * The target is made of users, of groups, of clients (`connectionId`), or of everyone. Its hub only accepts who the server authorizes.
 */
export interface ProximityManagement {
    /** Cuts the connections of the target, on every contract. The clients come back by themselves, if the hub still accepts them. */
    Disconnect(): void;
    /** The same, on these contracts only: `Disconnect([orders.path])`. */
    Disconnect(contracts: string[]): void;
    /** Cuts only what the target has in this session: the other devices of the user stay connected. The server has to know the sessions, with `MapProximityManagement(c => …)`. */
    DisconnectSession(session: string): void;
}

/** The object of the contract, for `endPoint.connect`. */
export const monitoringContract: ProximityContract<ProximityMonitoring> = {
    path: "signalr.proximity.iproximitymonitoring",
    signatures: {
        List: [{ key: "Void List()", args: 0 }, { key: "Void List(System.String[])", args: 1 }],
        Listed: "Void Listed(SignalR.Proximity.ProximityConnectionInfo[])",
        Connected: "Void Connected(SignalR.Proximity.ProximityConnectionInfo)",
        Disconnected: "Void Disconnected(SignalR.Proximity.ProximityConnectionInfo, Boolean)",
    },
};

/** The object of the contract, for `endPoint.connect`. */
export const managementContract: ProximityContract<ProximityManagement> = {
    path: "signalr.proximity.iproximitymanagement",
    signatures: {
        Disconnect: [{ key: "Void Disconnect()", args: 0 }, { key: "Void Disconnect(System.String[])", args: 1 }],
        DisconnectSession: "Void DisconnectSession(System.String)",
    },
};
