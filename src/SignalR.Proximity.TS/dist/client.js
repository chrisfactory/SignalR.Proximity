import { keysOf } from "./contract";
/** Receives the messages of a contract. */
export class ProximityClient {
    /** Obtained from the connection. */
    constructor(_connection, _contract) {
        this._connection = _connection;
        this._contract = _contract;
        this._attached = new Map();
    }
    /**
     * Calls the methods of this object when messages arrive. Attaching it again changes nothing.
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
            const handler = method.bind(instance);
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
}
