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

/** The server has answered that it does not accept this connection. SignalR only gives the status in the text of its error. */
function isRefusal(error: Error | undefined): boolean {
    return /status code[^']*'(401|403|404)'/i.test(error?.message ?? "");
}

/** For the first start: a refusal is final, as a wrong address or a missing right would be. */
export function untilRefused(policy: IRetryPolicy): IRetryPolicy {
    return { nextRetryDelayInMilliseconds: context => isRefusal(context.retryReason) ? null : policy.nextRetryDelayInMilliseconds(context) };
}

/** After a cut: the server did accept this connection, so a refusal may not last. It is told once per cut. */
export function tellingRefusal(policy: IRetryPolicy, onRefused: (error: Error) => void): IRetryPolicy {
    let told = false;
    return {
        nextRetryDelayInMilliseconds(context: RetryContext) {
            if (context.previousRetryCount === 0) told = false;
            if (!told && isRefusal(context.retryReason)) {
                told = true;
                onRefused(context.retryReason);
            }
            return policy.nextRetryDelayInMilliseconds(context);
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
