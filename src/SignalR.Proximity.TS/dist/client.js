import { keysOf } from "./contract.js";
/** Receives the messages of a contract. */
export class ProximityClient {
    /** Obtained from the connection. */
    constructor(_connection, _contract, _groups, _report) {
        this._connection = _connection;
        this._contract = _contract;
        this._groups = _groups;
        this._report = _report;
        this._attached = new Map();
        // A connection may only send, and still be a target: without this, SignalR warns about each message that nobody receives.
        for (const key of Object.values(_contract.signatures).flatMap(keysOf))
            _connection.on(key, () => { });
    }
    /**
     * Calls the methods of this object when messages arrive. Attaching it again changes nothing. An error of a method is logged.
     * @param instance An implementation of the contract.
     */
    attach(instance) {
        if (this._attached.has(instance))
            return;
        const handlers = Object.entries(this._contract.signatures).flatMap(([name, signature]) => {
            const method = instance[name];
            // The compiler sees it, except in JavaScript or behind "any": nothing would ever arrive.
            if (typeof method !== "function")
                throw new TypeError(`The object to attach has no method '${name}', which its contract declares.`);
            const handler = async (...args) => {
                try {
                    await method.apply(instance, args);
                }
                catch (error) {
                    this._report(`A receiver of ${this._contract.path} failed on ${name}.`, error);
                }
            };
            return keysOf(signature).map(key => ({ key, handler }));
        });
        for (const { key, handler } of handlers)
            this._connection.on(key, handler);
        this._attached.set(instance, handlers);
    }
    /**
     * Stops calling the methods of this object.
     * @param instance The object given to attach.
     */
    detach(instance) {
        for (const { key, handler } of this._attached.get(instance) ?? [])
            this._connection.off(key, handler);
        this._attached.delete(instance);
    }
    /**
     * Joins these groups, once the connection is started. Fails when the connection is closed or when the server refuses a group: none is then joined.
     * A connection that comes back by itself after a cut joins them again.
     */
    joinGroups(...groups) {
        return this._groups.join(groups);
    }
    /** Quits these groups. Fails when the connection is closed. */
    quitGroups(...groups) {
        return this._groups.quit(groups);
    }
}
