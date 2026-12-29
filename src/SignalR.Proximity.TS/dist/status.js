/** The state of a connection, and those who follow it. They are called in the order of the changes. */
export class ConnectionStatus {
    constructor(_onError) {
        this._onError = _onError;
        this._onConnected = new Set();
        this._onStateChanged = new Set();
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
    }
    /** Ready to use, for the first time or again. */
    connected() {
        this.change("Connected");
        this._call(this._onConnected);
    }
    onConnected(callback) {
        return subscribe(this._onConnected, callback);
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
