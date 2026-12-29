import type { HubConnection } from "@microsoft/signalr";
import { ProximityContract } from "./contract";
/** Receives the messages of a contract. */
export declare class ProximityClient<TContract extends object> {
    private readonly _connection;
    private readonly _contract;
    private readonly _attached;
    /** Obtained from the connection. */
    constructor(_connection: HubConnection, _contract: ProximityContract<TContract>);
    /**
     * Calls the methods of this object when messages arrive. Attaching it again changes nothing.
     * @param instance An implementation of the contract.
     */
    attach(instance: TContract): void;
    /**
     * Stops calling the methods of this object.
     * @param instance The object given to attach.
     */
    detach(instance: TContract): void;
}
