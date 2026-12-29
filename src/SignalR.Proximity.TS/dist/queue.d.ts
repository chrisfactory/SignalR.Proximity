/** Everything a connection sends: one item at a time, in the order they came. */
export declare class SendQueue {
    static readonly capacity = 10000;
    private _last;
    private _waiting;
    private _done;
    /** Adds an item, and returns its result. */
    send(item: () => Promise<void>): Promise<void>;
    /** Waits for everything added so far to be sent, and gives up once nothing has moved for a while. */
    flush(patience: number): Promise<void>;
}
