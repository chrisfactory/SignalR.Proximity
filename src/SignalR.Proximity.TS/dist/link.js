import { Reported } from "./log.js";
/** Talks to the hub of a contract. */
export class HubLink {
    constructor(connection, contract, queue, report) {
        this.connection = connection;
        this.contract = contract;
        this.queue = queue;
        this.report = report;
    }
    /** The only method of every hub: sends a message of a contract, or changes the groups of the connection. */
    async interact(scope, key = null, args = []) {
        await this.connection.invoke("Interact", { Scope: scope, Argument: key, Arguments: null }, args);
    }
    /** Runs in the queue. The error goes to whoever awaits the result, or to the logger. */
    enqueue(item, problem) {
        return Reported.of(this.queue.send(item), problem, this.report);
    }
    /** The same, once the previous items are over and before the next ones start. */
    enqueueAlone(item, problem) {
        return Reported.of(this.queue.sendAlone(item), problem, this.report);
    }
}
