/**
 * Everything a connection sends, in the order it came. An item starts without waiting for the answers to the previous ones:
 * otherwise each message would cost a round trip. The server runs the calls of a client one at a time, in their order.
 */
export class SendQueue {
    static readonly capacity = 10_000;
    /** How many items wait for their answer at the same time. */
    private static readonly _mostUnderWay = 100;

    private readonly _waiting: { start: () => Promise<void>; isAlone: boolean }[] = [];
    private _underWay = 0;
    private _aloneUnderWay = false;
    private _done = 0;

    /**
     * Adds an item, and returns its result.
     * @param always Even when the queue is full: for a caller that has its own limit.
     */
    send(item: () => Promise<void>, always = false): Promise<void> {
        return (always ? undefined : this._isFull()) ?? this._add(item, false);
    }

    /**
     * Adds an item that starts once the previous ones are over, and ends before the next ones start.
     * @param always Even when the queue is full: for what the connection itself needs.
     */
    sendAlone(item: () => Promise<void>, always = false): Promise<void> {
        return (always ? undefined : this._isFull()) ?? this._add(item, true);
    }

    /** Waits for everything added so far to be sent, and gives up once nothing has moved for a while. */
    async flush(patience: number): Promise<void> {
        let flushed = false;
        const all = this._add(async () => { }, true).then(() => { flushed = true; });
        for (let done = -1; !flushed && done !== this._done;) {
            done = this._done;
            let timer: ReturnType<typeof setTimeout> | undefined;
            await Promise.race([all, new Promise(resolve => timer = setTimeout(resolve, patience))]);
            clearTimeout(timer);
        }
    }

    private _isFull(): Promise<void> | undefined {
        if (this._waiting.length + this._underWay >= SendQueue.capacity) return Promise.reject(new Error(`Not sent: ${SendQueue.capacity} others are already waiting.`));
    }

    private _add(item: () => Promise<void>, isAlone: boolean): Promise<void> {
        return new Promise((resolve, reject) => {
            this._waiting.push({ start: () => item().then(resolve, reject), isAlone });
            this._startNext();
        });
    }

    private _startNext(): void {
        while (this._waiting.length > 0) {
            const { start, isAlone } = this._waiting[0];
            if (this._underWay >= (isAlone || this._aloneUnderWay ? 1 : SendQueue._mostUnderWay)) return;
            this._waiting.shift();
            this._underWay++;
            this._aloneUnderWay = isAlone;
            start().then(() => {
                this._underWay--;
                this._done++;
                this._startNext();
            });
        }
    }
}
