import { HubConnectionBuilder, IHttpConnectionOptions } from "@microsoft/signalr";
import { ProximityConnection } from "./connection";
import { ProximityContract } from "./contract";

/** A server that hosts the hubs of contracts. Its settings apply to the connections opened afterwards. */
export class ProximityEndPoint {
    private readonly _url: string;
    private readonly _options: IHttpConnectionOptions = {};
    private _userName?: string;
    private _retryDelays?: number[];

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

    /** The delays, in milliseconds, before each attempt to come back after a cut. */
    withAutomaticReconnect(retryDelays?: number[]): this {
        this._retryDelays = retryDelays;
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
        const builder = new HubConnectionBuilder().withUrl(url, options);
        const connection = this._retryDelays ? builder.withAutomaticReconnect(this._retryDelays) : builder.withAutomaticReconnect();
        return new ProximityConnection(connection.build(), contract);
    }
}
