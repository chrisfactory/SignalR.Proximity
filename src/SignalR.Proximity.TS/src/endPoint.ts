import { HubConnectionBuilder, IHttpConnectionOptions, IRetryPolicy } from "@microsoft/signalr";
import { ProximityConnection } from "./connection";
import { ProximityContract } from "./contract";
import { defaultDelays, endless, listOf, unlessRefused } from "./retry";

/** A server that hosts the hubs of contracts. Its settings apply to the connections opened afterwards. */
export class ProximityEndPoint {
    private readonly _url: string;
    private readonly _options: IHttpConnectionOptions = {};
    private _userName?: string;
    private _retryPolicy = listOf(defaultDelays);

    /**
     * @param url The address of the server, without the path of a contract.
     */
    constructor(url: string) {
        this._url = url.endsWith("/") ? url : url + "/";
    }

    /** Sends this name in the "username" header and query string, for a server that reads it. It proves nothing. */
    withUserName(userName: string): this {
        this._userName = userName;
        return this;
    }

    /**
     * Keeps trying for as long as the page is open, at the first start and after each cut.
     * The attempts are more and more spaced out, and only end with stop() or when the server refuses the connection (401, 403, 404).
     * @param maxDelay The longest delay between two attempts, in milliseconds.
     */
    keepConnected(maxDelay = 30_000): this {
        this._retryPolicy = endless(maxDelay);
        return this;
    }

    /**
     * Chooses when to try again, at the first start and after each cut. By default: at once, then after 2, 10 and 30 seconds.
     * @param retry The delays before each attempt, in milliseconds, or a policy of SignalR.
     */
    withAutomaticReconnect(retry: readonly number[] | IRetryPolicy = defaultDelays): this {
        this._retryPolicy = "nextRetryDelayInMilliseconds" in retry ? retry : listOf(retry);
        return this;
    }

    /** Changes the HTTP options of SignalR, such as accessTokenFactory. */
    configureConnection(configure: (options: IHttpConnectionOptions) => void): this {
        configure(this._options);
        return this;
    }

    /**
     * Opens a contract. The connection still has to be started.
     * @param contract The object generated for the contract.
     */
    connect<TContract extends object>(contract: ProximityContract<TContract>): ProximityConnection<TContract> {
        const options = { ...this._options };
        let url = this._url + contract.path;
        if (this._userName) {
            options.headers = { ...options.headers, username: this._userName };
            // WebSockets have no header in a browser.
            url += `?username=${encodeURIComponent(this._userName)}`;
        }
        const policy = unlessRefused(this._retryPolicy, error => console.error(`The server refuses the connection of ${contract.path}.`, error));
        return new ProximityConnection(new HubConnectionBuilder().withUrl(url, options).withAutomaticReconnect(policy).build(), contract, policy);
    }
}
