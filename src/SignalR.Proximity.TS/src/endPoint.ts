import { HubConnectionBuilder, IHttpConnectionOptions, IRetryPolicy } from "@microsoft/signalr";
import { ProximityConnection } from "./connection.js";
import { ProximityContract } from "./contract.js";
import { ProximityLogger, reportTo } from "./log.js";
import { defaultDelays, KeepConnectedPolicy, listOf, Retries } from "./retry.js";

/** A server that hosts the hubs of contracts. Its settings apply to the connections opened afterwards. */
export class ProximityEndPoint {
    private readonly _url: string;
    private readonly _options: IHttpConnectionOptions = {};
    private _userName?: string;
    private _logger?: ProximityLogger;
    private _retryPolicy: IRetryPolicy = listOf(defaultDelays);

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
     * Keeps trying for as long as the server is absent, at the first start and after each cut.
     * The attempts are more and more spaced out. They end with stop(), or when the server refuses the connection, which onRefused tells.
     * @param maxDelay The longest delay between two attempts, in milliseconds. More than zero.
     */
    keepConnected(maxDelay = 30_000): this {
        if (!(maxDelay > 0)) throw new RangeError(`The longest delay between two attempts must be more than zero: ${maxDelay}.`);
        this._retryPolicy = new KeepConnectedPolicy(maxDelay);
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

    /**
     * Chooses where the errors go when nobody awaits them. By default: the console.
     * @param logger A function that receives them, or a logger of SignalR, which then also receives what SignalR writes.
     */
    withLogger(logger: ProximityLogger): this {
        this._logger = logger;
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
     * @param path The path of the hub, when the server does not map it on the one of its contract.
     */
    connect<TContract extends object>(contract: ProximityContract<TContract>, path = contract.path): ProximityConnection<TContract> {
        const options = { ...this._options };
        let url = this._url + path.replace(/^\//, "");
        if (this._userName) {
            options.headers = { ...options.headers, username: this._userName };
            // WebSockets have no header in a browser.
            url += `${url.includes("?") ? "&" : "?"}username=${encodeURIComponent(this._userName)}`;
        }
        const retries = new Retries(this._retryPolicy);
        if (options.accessTokenFactory) options.accessTokenFactory = retries.watch(options.accessTokenFactory);
        const builder = new HubConnectionBuilder().withUrl(url, options).withAutomaticReconnect(retries);
        if (typeof this._logger === "object") builder.configureLogging(this._logger);
        return new ProximityConnection(builder.build(), contract, retries, reportTo(this._logger));
    }
}
