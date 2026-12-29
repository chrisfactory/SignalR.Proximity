import { TimeoutError } from "@microsoft/signalr";
import { refusalOf } from "./refusal.js";
/** The delays of SignalR. */
export const defaultDelays = [0, 2000, 10000, 30000];
/** Gives up after the last delay. */
export function listOf(delays) {
    return { nextRetryDelayInMilliseconds: context => delays[context.previousRetryCount] ?? null };
}
/** Never gives up on an absent server. The delay grows, and differs from page to page so that they do not all come back at once. */
export class KeepConnectedPolicy {
    constructor(_maxDelay) {
        this._maxDelay = _maxDelay;
    }
    nextRetryDelayInMilliseconds(context) {
        return Math.min(this._maxDelay, 1000 * 2 ** context.previousRetryCount) * (0.5 + Math.random() / 2);
    }
}
/**
 * Chooses the next attempt of a connection: the retry policy, and what to do when the server refuses.
 * SignalR asks it after a cut, the connection for the attempts it makes itself.
 */
export class Retries {
    constructor(_policy) {
        this._policy = _policy;
        /** SignalR closes the connection instead of trying again while the connection does it. */
        this.paused = false;
        /** The server does not accept the connection. */
        this.onRefused = () => { };
        /** The server no longer has the hub, for now. */
        this.onMissing = () => { };
        this._wasConnected = false;
        this._toldRefused = false;
        this._toldMissing = false;
        this._unauthorized = false;
    }
    /** A start, or a cut. */
    begin() {
        this._toldRefused = this._toldMissing = this._unauthorized = false;
    }
    connected() {
        this._wasConnected = true;
    }
    nextRetryDelayInMilliseconds(context) {
        if (this.paused)
            return null;
        if (context.previousRetryCount > 0)
            return this.next(context, false);
        // This is the reason of the cut, not the answer to an attempt.
        this.begin();
        return this._policy.nextRetryDelayInMilliseconds(context);
    }
    /** The delay before the next attempt, null to give up. */
    next(context, isStart) {
        const refusal = refusalOf(context.retryReason);
        if (!refusal)
            return this._policy.nextRetryDelayInMilliseconds(context);
        const keeps = this._policy instanceof KeepConnectedPolicy;
        // The hub was there: the server is being replaced.
        if (refusal.statusCode === 404 && this._wasConnected && (keeps || !isStart)) {
            if (!this._toldMissing)
                this.onMissing(refusal.error);
            this._toldMissing = true;
            return this._policy.nextRetryDelayInMilliseconds(context);
        }
        if (keeps && !isStart && refusal.statusCode === 401 && !this._unauthorized) {
            // A session renewed by the page may arrive just after the cut: one more attempt.
            this._unauthorized = true;
            return this._policy.nextRetryDelayInMilliseconds(context);
        }
        const delay = keeps || isStart ? null : this._policy.nextRetryDelayInMilliseconds(context);
        if (!this._toldRefused)
            this.onRefused(refusal, isStart, delay === null);
        this._toldRefused = true;
        return delay;
    }
}
/** Waits, unless the signal ends the wait with its own error. */
export function wait(delay, signal) {
    return new Promise((resolve, reject) => {
        signal.throwIfAborted();
        const stop = () => { clearTimeout(timer); reject(signal.reason); };
        const timer = setTimeout(() => { signal.removeEventListener("abort", stop); resolve(); }, delay);
        signal.addEventListener("abort", stop, { once: true });
    });
}
/** The result of an operation, unless the signal ends the wait first with its own error. */
export async function unlessAborted(operation, signal) {
    let stop = () => { };
    const aborted = new Promise((_, reject) => stop = () => reject(signal.reason));
    signal.addEventListener("abort", stop, { once: true });
    try {
        await Promise.race([operation, aborted]);
    }
    finally {
        signal.removeEventListener("abort", stop);
    }
}
/** The result of an operation, or a TimeoutError. */
export async function within(delay, operation, problem) {
    let timer;
    try {
        await Promise.race([operation, new Promise((_, reject) => timer = setTimeout(() => reject(new TimeoutError(problem)), delay))]);
    }
    finally {
        clearTimeout(timer);
    }
}
