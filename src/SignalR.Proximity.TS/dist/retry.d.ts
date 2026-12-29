import { IRetryPolicy, RetryContext } from "@microsoft/signalr";
/** The delays of SignalR. */
export declare const defaultDelays: readonly number[];
/** Gives up after the last delay. */
export declare function listOf(delays: readonly number[]): IRetryPolicy;
/** Never gives up. The delay grows, and differs from page to page so that they do not all come back at once. */
export declare function endless(maxDelay: number): IRetryPolicy;
/** For the first start: a refusal is final, as a wrong address or a missing right would be. */
export declare function untilRefused(policy: IRetryPolicy): IRetryPolicy;
/** After a cut: the server did accept this connection, so a refusal may not last. It is told once per cut. */
export declare function tellingRefusal(policy: IRetryPolicy, onRefused: (error: Error) => void): IRetryPolicy;
/** What SignalR is given: it closes the connection instead of trying again while the attempts are made here. */
export declare class SignalRPolicy implements IRetryPolicy {
    readonly policy: IRetryPolicy;
    paused: boolean;
    constructor(policy: IRetryPolicy);
    nextRetryDelayInMilliseconds(context: RetryContext): number | null;
}
/** Waits, unless the signal ends the wait with its own error. */
export declare function wait(delay: number, signal: AbortSignal): Promise<void>;
/** The result of an operation, unless the signal ends the wait first with its own error. */
export declare function unlessAborted(operation: Promise<void>, signal: AbortSignal): Promise<void>;
/** The result of an operation, or a TimeoutError. */
export declare function within(delay: number, operation: Promise<void>, problem: string): Promise<void>;
