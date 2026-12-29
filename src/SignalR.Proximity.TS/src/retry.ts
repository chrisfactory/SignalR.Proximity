import { IRetryPolicy, RetryContext, TimeoutError } from "@microsoft/signalr";
import { ConnectionRefusal, refusalOf } from "./refusal.js";

/** The delays of SignalR. */
export const defaultDelays: readonly number[] = [0, 2000, 10000, 30000];

/** Gives up after the last delay. */
export function listOf(delays: readonly number[]): IRetryPolicy {
    return { nextRetryDelayInMilliseconds: context => delays[context.previousRetryCount] ?? null };
}

/** Never gives up on an absent server. The delay grows, and differs from page to page so that they do not all come back at once. */
export class KeepConnectedPolicy implements IRetryPolicy {
    constructor(private readonly _maxDelay: number) {
    }

    nextRetryDelayInMilliseconds(context: RetryContext): number {
        return Math.min(this._maxDelay, 1000 * 2 ** context.previousRetryCount) * (0.5 + Math.random() / 2);
    }
}

/**
 * Chooses the next attempt of a connection: the retry policy, and what to do when the server refuses.
 * SignalR asks it after a cut, the connection for the attempts it makes itself.
 */
export class Retries implements IRetryPolicy {
    /** SignalR closes the connection instead of trying again while the connection does it. */
    paused = false;
    /** The server does not accept the connection. */
    onRefused: (refusal: ConnectionRefusal, isStart: boolean, isLast: boolean) => void = () => { };
    /** The server no longer has the hub, for now. */
    onMissing: (error: Error) => void = () => { };
    private _wasConnected = false;
    private _toldRefused = false;
    private _toldMissing = false;
    private _unauthorized = false;

    constructor(private readonly _policy: IRetryPolicy) {
    }

    /** A start, or a cut. */
    begin(): void {
        this._toldRefused = this._toldMissing = this._unauthorized = false;
    }

    connected(): void {
        this._wasConnected = true;
    }

    nextRetryDelayInMilliseconds(context: RetryContext): number | null {
        if (this.paused) return null;
        if (context.previousRetryCount > 0) return this.next(context, false);
        // This is the reason of the cut, not the answer to an attempt.
        this.begin();
        return this._policy.nextRetryDelayInMilliseconds(context);
    }

    /** The delay before the next attempt, null to give up. */
    next(context: RetryContext, isStart: boolean): number | null {
        const refusal = refusalOf(context.retryReason);
        if (!refusal) return this._policy.nextRetryDelayInMilliseconds(context);
        const keeps = this._policy instanceof KeepConnectedPolicy;
        // The hub was there: the server is being replaced.
        if (refusal.statusCode === 404 && this._wasConnected && (keeps || !isStart)) {
            if (!this._toldMissing) this.onMissing(refusal.error);
            this._toldMissing = true;
            return this._policy.nextRetryDelayInMilliseconds(context);
        }
        if (keeps && !isStart && refusal.statusCode === 401 && !this._unauthorized) {
            // A session renewed by the page may arrive just after the cut: one more attempt.
            this._unauthorized = true;
            return this._policy.nextRetryDelayInMilliseconds(context);
        }
        const delay = keeps || isStart ? null : this._policy.nextRetryDelayInMilliseconds(context);
        if (!this._toldRefused) this.onRefused(refusal, isStart, delay === null);
        this._toldRefused = true;
        return delay;
    }
}

/** Waits, unless the signal ends the wait with its own error. */
export function wait(delay: number, signal: AbortSignal): Promise<void> {
    return new Promise((resolve, reject) => {
        signal.throwIfAborted();
        const stop = () => { clearTimeout(timer); reject(signal.reason); };
        const timer = setTimeout(() => { signal.removeEventListener("abort", stop); resolve(); }, delay);
        signal.addEventListener("abort", stop, { once: true });
    });
}

/** The result of an operation, unless the signal ends the wait first with its own error. */
export async function unlessAborted(operation: Promise<void>, signal: AbortSignal): Promise<void> {
    let stop = () => { };
    const aborted = new Promise<never>((_, reject) => stop = () => reject(signal.reason));
    signal.addEventListener("abort", stop, { once: true });
    try {
        await Promise.race([operation, aborted]);
    } finally {
        signal.removeEventListener("abort", stop);
    }
}

/** The result of an operation, or a TimeoutError. */
export async function within(delay: number, operation: Promise<void>, problem: string): Promise<void> {
    let timer: ReturnType<typeof setTimeout> | undefined;
    try {
        await Promise.race([operation, new Promise<never>((_, reject) => timer = setTimeout(() => reject(new TimeoutError(problem)), delay))]);
    } finally {
        clearTimeout(timer);
    }
}
