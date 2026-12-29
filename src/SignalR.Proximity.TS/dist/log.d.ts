import { ILogger } from "@microsoft/signalr";
/** Receives the errors that the application does not wait for, or everything that the connection has to say. */
export type ProximityLogger = ILogger | ((error: Error) => void);
/** Tells what went wrong, and why. */
export type Report = (problem: string, error: unknown) => void;
export declare function reportTo(logger: ProximityLogger | undefined): Report;
/** An operation whose error goes to whoever awaits it, or to the logger when nobody does. */
export declare class Reported extends Promise<void> {
    private _awaited;
    static get [Symbol.species](): PromiseConstructor;
    static of(operation: Promise<void>, problem: string, report: Report): Promise<void>;
    then<TResult1 = void, TResult2 = never>(onfulfilled?: ((value: void) => TResult1 | PromiseLike<TResult1>) | null, onrejected?: ((reason: unknown) => TResult2 | PromiseLike<TResult2>) | null): Promise<TResult1 | TResult2>;
}
