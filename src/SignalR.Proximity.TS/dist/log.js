import { LogLevel } from "@microsoft/signalr";
export function reportTo(logger) {
    const report = logger === undefined ? (problem, error) => console.error(problem, error)
        : typeof logger === "function" ? (problem, error) => logger(Object.assign(new Error(`${problem} ${error}`), { cause: error }))
            : (problem, error) => logger.log(LogLevel.Error, `${problem} ${error}`);
    return (problem, error) => {
        try {
            report(problem, error);
        }
        catch (failure) {
            console.error("The logger failed.", failure, problem, error);
        }
    };
}
/** An operation whose error goes to whoever awaits it, or to the logger when nobody does. */
export class Reported extends Promise {
    constructor() {
        super(...arguments);
        this._awaited = false;
    }
    // What then() returns is an ordinary promise.
    static get [Symbol.species]() {
        return Promise;
    }
    static of(operation, problem, report) {
        const reported = new Reported((resolve, reject) => operation.then(resolve, reject));
        super.prototype.then.call(reported, undefined, error => {
            // An await just after the call is only seen a little later.
            setTimeout(() => { if (!reported._awaited)
                report(problem, error); });
        });
        return reported;
    }
    then(onfulfilled, onrejected) {
        this._awaited = true;
        return super.then(onfulfilled, onrejected);
    }
}
