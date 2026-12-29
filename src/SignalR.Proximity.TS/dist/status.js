/** The state of a connection, and those who follow it. They are called in the order of the changes. */
export class ConnectionStatus {
    constructor(_onError) {
        this._onError = _onError;
        this._onConnected = new Set();
        this._onStateChanged = new Set();
        this._onRefused = new Set();
        this._state = "Disconnected";
        this._calls = Promise.resolve();
    }
    get state() {
        return this._state;
    }
    change(state) {
        if (this._state === state)
            return;
        this._state = state;
        this._call(this._onStateChanged, state);
        if (state === "Disconnected") {
            this._lastRefusal?.();
            this._lastRefusal = undefined;
        }
    }
    /**
     * The server does not accept the connection.
     * @param isLast The attempts end: it is told once the connection is disconnected, so that the page may start it again at once.
     * @param otherwise Without any callback.
     */
    refused(refusal, isLast, otherwise) {
        const tell = () => this._onRefused.size > 0 ? this._call(this._onRefused, refusal) : otherwise();
        if (isLast)
            this._lastRefusal = tell;
        else
            tell();
    }
    /** Ready to use, for the first time or again. */
    connected() {
        this.change("Connected");
        this._call(this._onConnected);
    }
    onConnected(callback) {
        return subscribe(this._onConnected, callback);
    }
    onRefused(callback) {
        return subscribe(this._onRefused, callback);
    }
    onStateChanged(callback) {
        return subscribe(this._onStateChanged, callback);
    }
    _call(subscriptions, ...args) {
        const called = [...subscriptions];
        this._calls = this._calls.then(() => {
            for (const subscription of called) {
                // Asynchronous so that a failure, now or later, stops neither the others nor the connection.
                if (subscriptions.has(subscription))
                    (async () => subscription.callback(...args))().catch(this._onError);
            }
        });
    }
}
function subscribe(subscriptions, callback) {
    const subscription = { callback };
    subscriptions.add(subscription);
    return () => { subscriptions.delete(subscription); };
}
