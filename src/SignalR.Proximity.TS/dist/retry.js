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
        /** SignalR is bringing the connection back after a cut, and has not been told to give up. */
        this.isReturning = false;
        /** The server does not accept the connection. */
        this.onRefused = () => { };
        /** What nothing else would tell. */
        this.onProblem = () => { };
        this._wasConnected = false;
        this._toldRefused = false;
        this._told = new Set();
        this._unauthorized = false;
    }
    /** A start, or a cut. */
    begin() {
        this._toldRefused = this._unauthorized = false;
        this._told.clear();
    }
    connected() {
        this._wasConnected = true;
    }
    /** The server accepted an attempt, then its hub failed, or did not answer. */
    notOpened(error) {
        this._report("The server accepts the connection, but it could not be opened by its hub", error);
    }
    /** The application gives the token itself: its error is not an answer of the hub, whatever it looks like. */
    watch(getToken) {
        return async () => {
            this._tokenError = undefined;
            try {
                return await getToken();
            }
            catch (error) {
                this._tokenError = { error };
                throw error;
            }
        };
    }
    /** Once per start or cut. */
    _report(message, error) {
        if (!this._told.has(message))
            this.onProblem(message, error);
        this._told.add(message);
    }
    nextRetryDelayInMilliseconds(context) {
        if (this.paused)
            return null;
        // At first, this is the reason of the cut, not the answer to an attempt.
        if (context.previousRetryCount === 0)
            this.begin();
        const delay = context.previousRetryCount === 0 ? this._policy.nextRetryDelayInMilliseconds(context) : this.next(context, false);
        this.isReturning = delay !== null;
        return delay;
    }
    /** The delay before the next attempt, null to give up. */
    next(context, isStart) {
        const token = this._tokenError;
        if (token) {
            this._tokenError = undefined;
            this._report("The access token could not be obtained", token.error);
            return this._policy.nextRetryDelayInMilliseconds(context);
        }
        // So soon that SignalR had not finished to connect.
        if (/returned an error on close/i.test(context.retryReason?.message ?? ""))
            this.notOpened(context.retryReason);
        const refusal = refusalOf(context.retryReason);
        if (!refusal)
            return this._policy.nextRetryDelayInMilliseconds(context);
        const keeps = this._policy instanceof KeepConnectedPolicy;
        // The hub was there: the server is being replaced.
        if (refusal.statusCode === 404 && this._wasConnected && (keeps || !isStart)) {
            this._report("The server does not find the hub", refusal.error);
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
