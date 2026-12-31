/**
 * Everything a connection sends, in the order it came. An item starts without waiting for the answers to the previous ones:
 * otherwise each message would cost a round trip. The server runs the calls of a client one at a time, in their order.
 */
export declare class SendQueue {
    static readonly capacity = 10000;
    /** How many items wait for their answer at the same time. */
    private static readonly _mostUnderWay;
    private readonly _waiting;
    private _underWay;
    private _aloneUnderWay;
    private _done;
    /**
     * Adds an item, and returns its result.
     * @param always Even when the queue is full: for a caller that has its own limit.
     */
    send(item: () => Promise<void>, always?: boolean): Promise<void>;
    /**
     * Adds an item that starts once the previous ones are over, and ends before the next ones start.
     * @param always Even when the queue is full: for what the connection itself needs.
     */
    sendAlone(item: () => Promise<void>, always?: boolean): Promise<void>;
    /** Waits for everything added so far to be sent, and gives up once nothing has moved for a while. */
    flush(patience: number): Promise<void>;
    private _isFull;
    private _add;
    private _startNext;
}
