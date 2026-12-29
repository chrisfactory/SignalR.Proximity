import { IRetryPolicy, RetryContext } from "@microsoft/signalr";
import { ConnectionRefusal } from "./refusal.js";
/** The delays of SignalR. */
export declare const defaultDelays: readonly number[];
/** Gives up after the last delay. */
export declare function listOf(delays: readonly number[]): IRetryPolicy;
/** Never gives up on an absent server. The delay grows, and differs from page to page so that they do not all come back at once. */
export declare class KeepConnectedPolicy implements IRetryPolicy {
    private readonly _maxDelay;
    constructor(_maxDelay: number);
    nextRetryDelayInMilliseconds(context: RetryContext): number;
}
/**
 * Chooses the next attempt of a connection: the retry policy, and what to do when the server refuses.
 * SignalR asks it after a cut, the connection for the attempts it makes itself.
 */
export declare class Retries implements IRetryPolicy {
    private readonly _policy;
    /** SignalR closes the connection instead of trying again while the connection does it. */
    paused: boolean;
    /** SignalR is bringing the connection back after a cut, and has not been told to give up. */
    isReturning: boolean;
    /** The server does not accept the connection. */
    onRefused: (refusal: ConnectionRefusal, isStart: boolean, isLast: boolean) => void;
    /** What nothing else would tell. */
    onProblem: (message: string, error: unknown) => void;
    private _wasConnected;
    private _toldRefused;
    private readonly _told;
    private _tokenError?;
    private _unauthorized;
    constructor(_policy: IRetryPolicy);
    /** A start, or a cut. */
    begin(): void;
    connected(): void;
    /** The server accepted an attempt, then its hub failed, or did not answer. */
    notOpened(error: unknown): void;
    /** The application gives the token itself: its error is not an answer of the hub, whatever it looks like. */
    watch(getToken: () => string | Promise<string>): () => Promise<string>;
    /** Once per start or cut. */
    private _report;
    nextRetryDelayInMilliseconds(context: RetryContext): number | null;
    /** The delay before the next attempt, null to give up. */
    next(context: RetryContext, isStart: boolean): number | null;
}
/** Waits, unless the signal ends the wait with its own error. */
export declare function wait(delay: number, signal: AbortSignal): Promise<void>;
/** The result of an operation, unless the signal ends the wait first with its own error. */
export declare function unlessAborted(operation: Promise<void>, signal: AbortSignal): Promise<void>;
/** The result of an operation, or a TimeoutError. */
export declare function within(delay: number, operation: Promise<void>, problem: string): Promise<void>;
