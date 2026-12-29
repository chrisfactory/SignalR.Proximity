import { HubConnectionBuilder } from "@microsoft/signalr";
import { ProximityConnection } from "./connection.js";
import { reportTo } from "./log.js";
import { defaultDelays, endless, listOf, SignalRPolicy, tellingRefusal, untilRefused } from "./retry.js";
/** A server that hosts the hubs of contracts. Its settings apply to the connections opened afterwards. */
export class ProximityEndPoint {
    /**
     * @param url The address of the server, without the path of a contract.
     */
    constructor(url) {
        this._options = {};
        this._retryPolicy = listOf(defaultDelays);
        this._url = url.endsWith("/") ? url : url + "/";
    }
    /** Sends this name in the "username" header and query string, for a server that reads it. It proves nothing. */
    withUserName(userName) {
        this._userName = userName;
        return this;
    }
    /**
     * Keeps trying for as long as the page is open, at the first start and after each cut.
     * The attempts are more and more spaced out. They end with stop(), or when the server refuses the first start (401, 403, 404).
     * @param maxDelay The longest delay between two attempts, in milliseconds.
     */
    keepConnected(maxDelay = 30000) {
        this._retryPolicy = endless(maxDelay);
        return this;
    }
    /**
     * Chooses when to try again, at the first start and after each cut. By default: at once, then after 2, 10 and 30 seconds.
     * @param retry The delays before each attempt, in milliseconds, or a policy of SignalR.
     */
    withAutomaticReconnect(retry = defaultDelays) {
        this._retryPolicy = "nextRetryDelayInMilliseconds" in retry ? retry : listOf(retry);
        return this;
    }
    /**
     * Chooses where the errors go when nobody awaits them. By default: the console.
     * @param logger A function that receives them, or a logger of SignalR, which then also receives what SignalR writes.
     */
    withLogger(logger) {
        this._logger = logger;
        return this;
    }
    /** Changes the HTTP options of SignalR, such as accessTokenFactory. */
    configureConnection(configure) {
        configure(this._options);
        return this;
    }
    /**
     * Opens a contract. The connection still has to be started.
     * @param contract The object generated for the contract.
     * @param path The path of the hub, when the server does not map it on the one of its contract.
     */
    connect(contract, path = contract.path) {
        const options = { ...this._options };
        let url = this._url + path.replace(/^\//, "");
        if (this._userName) {
            options.headers = { ...options.headers, username: this._userName };
            // WebSockets have no header in a browser.
            url += `?username=${encodeURIComponent(this._userName)}`;
        }
        const report = reportTo(this._logger);
        const afterCut = new SignalRPolicy(tellingRefusal(this._retryPolicy, error => report(`The server refuses the connection of ${contract.path}.`, error)));
        const builder = new HubConnectionBuilder().withUrl(url, options).withAutomaticReconnect(afterCut);
        if (typeof this._logger === "object")
            builder.configureLogging(this._logger);
        return new ProximityConnection(builder.build(), contract, untilRefused(this._retryPolicy), afterCut, report);
    }
}
