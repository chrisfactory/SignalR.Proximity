/** Everything a connection sends: one item at a time, in the order they came. */
export class SendQueue {
    constructor() {
        this._last = Promise.resolve();
        this._waiting = 0;
        this._done = 0;
    }
    /** Adds an item, and returns its result. */
    send(item) {
        if (this._waiting >= SendQueue.capacity)
            return Promise.reject(new Error(`Not sent: ${SendQueue.capacity} others are already waiting.`));
        this._waiting++;
        const result = this._last.then(item);
        const done = () => { this._waiting--; this._done++; };
        this._last = result.then(done, done);
        return result;
    }
    /** Waits for everything added so far to be sent, and gives up once nothing has moved for a while. */
    async flush(patience) {
        let flushed = false;
        const all = this._last.then(() => { flushed = true; });
        for (let done = -1; !flushed && done !== this._done;) {
            done = this._done;
            let timer;
            await Promise.race([all, new Promise(resolve => timer = setTimeout(resolve, patience))]);
            clearTimeout(timer);
        }
    }
}
SendQueue.capacity = 10000;
