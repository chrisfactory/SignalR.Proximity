import type { IRetryPolicy, RetryContext } from "@microsoft/signalr";

/** The delays of SignalR. */
export const defaultDelays: readonly number[] = [0, 2000, 10000, 30000];

/** Gives up after the last delay. */
export function listOf(delays: readonly number[]): IRetryPolicy {
    return { nextRetryDelayInMilliseconds: context => delays[context.previousRetryCount] ?? null };
}

/** Never gives up. The delay grows, and differs from page to page so that they do not all come back at once. */
export function endless(maxDelay: number): IRetryPolicy {
    return { nextRetryDelayInMilliseconds: context => Math.min(maxDelay, 1000 * 2 ** context.previousRetryCount) * (0.5 + Math.random() / 2) };
}

/** Follows another policy, except when the server has answered that it will not accept this connection. */
export function unlessRefused(policy: IRetryPolicy, onRefused: (error: Error) => void): IRetryPolicy {
    return {
        nextRetryDelayInMilliseconds(context: RetryContext) {
            // SignalR only gives the status in the text of its error.
            if (!/status code[^']*'(401|403|404)'/i.test(context.retryReason?.message)) return policy.nextRetryDelayInMilliseconds(context);
            onRefused(context.retryReason);
            return null;
        }
    };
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
