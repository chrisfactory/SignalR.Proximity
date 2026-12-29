import type { IRetryPolicy } from "@microsoft/signalr";
/** The delays of SignalR. */
export declare const defaultDelays: readonly number[];
/** Gives up after the last delay. */
export declare function listOf(delays: readonly number[]): IRetryPolicy;
/** Never gives up. The delay grows, and differs from page to page so that they do not all come back at once. */
export declare function endless(maxDelay: number): IRetryPolicy;
/** Follows another policy, except when the server has answered that it will not accept this connection. */
export declare function unlessRefused(policy: IRetryPolicy, onRefused: (error: Error) => void): IRetryPolicy;
/** Waits, unless the signal ends the wait with its own error. */
export declare function wait(delay: number, signal: AbortSignal): Promise<void>;
