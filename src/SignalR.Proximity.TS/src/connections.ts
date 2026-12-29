import type { ProximityContract } from "./contract.js";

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
    /** Tells every participant that connections have been cut, whoever asked for it. Users without a name are not in the list. */
    Disconnected(users: string[], connections: number): void;
}

/** The object of the contract, for `endPoint.connect`. */
export const connectionsContract: ProximityContract<ProximityConnections> = {
    path: "signalr.proximity.iproximityconnections",
    signatures: {
        Disconnect: [{ key: "Void Disconnect()", args: 0 }, { key: "Void Disconnect(System.String[])", args: 1 }],
        Disconnected: "Void Disconnected(System.String[], Int32)",
    },
};
