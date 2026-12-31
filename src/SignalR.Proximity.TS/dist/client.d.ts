import type { HubConnection } from "@microsoft/signalr";
import { ProximityContract } from "./contract.js";
import type { JoinedGroups } from "./groups.js";
import type { Report } from "./log.js";
/** Receives the messages of a contract. */
export declare class ProximityClient<TContract extends object> {
    private readonly _connection;
    private readonly _contract;
    private readonly _groups;
    private readonly _report;
    private readonly _attached;
    /** Obtained from the connection. */
    constructor(_connection: HubConnection, _contract: ProximityContract<TContract>, _groups: JoinedGroups, _report: Report);
    /**
     * Calls the methods of this object when messages arrive. Attaching it again changes nothing. An error of a method is logged.
     * @param instance An implementation of the contract.
     */
    attach(instance: TContract): void;
    /**
     * Stops calling the methods of this object.
     * @param instance The object given to attach.
     */
    detach(instance: TContract): void;
    /**
     * Joins these groups, once the connection is started. Fails when the connection is closed or when the server refuses a group: none is then joined.
     * A connection that comes back by itself after a cut joins them again.
     */
    joinGroups(...groups: string[]): Promise<void>;
    /** Quits these groups. Fails when the connection is closed. */
    quitGroups(...groups: string[]): Promise<void>;
}
