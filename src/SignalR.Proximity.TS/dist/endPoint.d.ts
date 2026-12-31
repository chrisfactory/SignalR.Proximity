import { IHttpConnectionOptions, IRetryPolicy } from "@microsoft/signalr";
import { ProximityConnection } from "./connection.js";
import { ProximityContract } from "./contract.js";
import { ProximityLogger } from "./log.js";
/** A server that hosts the hubs of contracts. Its settings apply to the connections opened afterwards. */
export declare class ProximityEndPoint {
    private readonly _url;
    private readonly _options;
    private _userName?;
    private _logger?;
    private _retryPolicy;
    /**
     * @param url The address of the server, without the path of a contract.
     */
    constructor(url: string);
    /** Sends this name in the "username" header and query string, for a server that reads it. It proves nothing. */
    withUserName(userName: string): this;
    /**
     * Keeps trying for as long as the server is absent, at the first start and after each cut.
     * The attempts are more and more spaced out. They end with stop(), or when the server refuses the connection, which onRefused tells.
     * @param maxDelay The longest delay between two attempts, in milliseconds. More than zero.
     */
    keepConnected(maxDelay?: number): this;
    /**
     * Chooses when to try again, at the first start and after each cut. By default: at once, then after 2, 10 and 30 seconds.
     * @param retry The delays before each attempt, in milliseconds, or a policy of SignalR.
     */
    withAutomaticReconnect(retry?: readonly number[] | IRetryPolicy): this;
    /**
     * Chooses where the errors go when nobody awaits them. By default: the console.
     * @param logger A function that receives them, or a logger of SignalR, which then also receives what SignalR writes.
     */
    withLogger(logger: ProximityLogger): this;
    /** Changes the HTTP options of SignalR, such as accessTokenFactory. */
    configureConnection(configure: (options: IHttpConnectionOptions) => void): this;
    /**
     * Opens a contract. The connection still has to be started.
     * @param contract The object generated for the contract.
     * @param path The path of the hub, when the server does not map it on the one of its contract.
     */
    connect<TContract extends object>(contract: ProximityContract<TContract>, path?: string): ProximityConnection<TContract>;
}
