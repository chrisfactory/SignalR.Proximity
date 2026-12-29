import { ILogger, LogLevel } from "@microsoft/signalr";

/** Receives the errors that the application does not wait for, or everything that the connection has to say. */
export type ProximityLogger = ILogger | ((error: Error) => void);

/** Tells what went wrong, and why. */
export type Report = (problem: string, error: unknown) => void;

export function reportTo(logger: ProximityLogger | undefined): Report {
    const report: Report =
        logger === undefined ? (problem, error) => console.error(problem, error)
        : typeof logger === "function" ? (problem, error) => logger(Object.assign(new Error(`${problem} ${error}`), { cause: error }))
        : (problem, error) => logger.log(LogLevel.Error, `${problem} ${error}`);
    return (problem, error) => {
        try {
            report(problem, error);
        } catch (failure) {
            console.error("The logger failed.", failure, problem, error);
        }
    };
}

/** An operation whose error goes to whoever awaits it, or to the logger when nobody does. */
export class Reported extends Promise<void> {
    private _awaited = false;

    // What then() returns is an ordinary promise.
    static get [Symbol.species]() {
        return Promise;
    }

    static of(operation: Promise<void>, problem: string, report: Report): Promise<void> {
        const reported = new Reported((resolve, reject) => operation.then(resolve, reject));
        super.prototype.then.call(reported, undefined, error => {
            // An await just after the call is only seen a little later.
            setTimeout(() => { if (!reported._awaited) report(problem, error); });
        });
        return reported;
    }

    then<TResult1 = void, TResult2 = never>(
        onfulfilled?: ((value: void) => TResult1 | PromiseLike<TResult1>) | null,
        onrejected?: ((reason: unknown) => TResult2 | PromiseLike<TResult2>) | null
    ): Promise<TResult1 | TResult2> {
        this._awaited = true;
        return super.then(onfulfilled, onrejected);
    }
}
