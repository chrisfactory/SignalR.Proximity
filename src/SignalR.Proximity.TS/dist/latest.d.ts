import type { HubLink, Scope } from "./link.js";
import type { ConnectionStatus } from "./status.js";
/**
 * The calls of which only the latest matters: one leaves at once, then no more than one per delay, and the last one always leaves.
 * A call replaces the one that waits for the same targets, with the same method and the same key. While the connection is being made or comes back,
 * it waits; one that was under way during a cut leaves again, unless a newer one has replaced it.
 */
export declare class LatestCalls {
    private readonly _link;
    private readonly _status;
    private readonly _targets;
    private _count;
    private _connections;
    constructor(_link: HubLink, _status: ConnectionStatus);
    add(scope: Scope, method: string, key: string | undefined, delay: number, send: () => Promise<void>): void;
    /**
     * What waits for these targets leaves now: an ordinary message does not overtake it.
     * Without waiting for the state to be Connected: SignalR may already be, and the message would then be the first one.
     */
    sendWaiting(scope: Scope): void;
    /** Puts everything that waits in the queue, even without a connection: the errors then say what is lost. */
    sendAll(): void;
    private get _canSend();
    private _slots;
    private _advance;
    private _pause;
    private _sendOrGiveUp;
    /** There was no cut since, or it is not known yet: the call would fail again. */
    private _hasFailedHere;
    /** A newer call replaces it, but a refusal must be told. */
    private _tellIfRefused;
    private _send;
    private _report;
}
