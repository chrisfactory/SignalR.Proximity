import { IHttpConnectionOptions } from "@microsoft/signalr";
import { ProximityConnection } from "./connection";
import { ProximityContract } from "./contract";
/** A server that hosts the hubs of contracts. Its settings apply to the connections opened afterwards. */
export declare class ProximityEndPoint {
    private readonly _url;
    private readonly _options;
    private _userName?;
    private _retryDelays?;
    /**
     * @param url The address of the server, without the path of a contract.
     */
    constructor(url: string);
    /** Sends this name in the "username" header and query string, for a server that reads it. It proves nothing. */
    withUserName(userName: string): this;
    /** The delays, in milliseconds, before each attempt to come back after a cut. */
    withAutomaticReconnect(retryDelays?: number[]): this;
    /** Changes the HTTP options of SignalR, such as accessTokenFactory. */
    configureConnection(configure: (options: IHttpConnectionOptions) => void): this;
    /**
     * Opens a contract. The connection still has to be started.
     * @param contract The object generated for the contract.
     */
    connect<TContract extends object>(contract: ProximityContract<TContract>): ProximityConnection<TContract>;
}
