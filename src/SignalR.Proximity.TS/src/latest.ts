import type { HubLink, Scope } from "./link.js";
import { SendQueue } from "./queue.js";
import type { ConnectionStatus } from "./status.js";

/** A call to the hub. It is given again after a cut. */
interface Call {
    readonly send: () => Promise<void>;
}

interface Slot {
    delay: number;
    /** The newest call, sent or not. */
    latest?: Call;
    waiting?: Call;
    timer?: ReturnType<typeof setTimeout>;
    underWay: number;
    readonly remove: () => void;
}

/**
 * The calls of which only the latest matters: one leaves at once, then no more than one per delay, and the last one always leaves.
 * A call replaces the one that waits for the same targets, with the same method and the same key. While the connection is being made or comes back,
 * it waits; one that was under way during a cut leaves again, unless a newer one has replaced it.
 */
export class LatestCalls {
    private readonly _targets = new Map<string, Map<string, Slot>>();
    private _count = 0;
    private _connections = 0;

    constructor(private readonly _link: HubLink, private readonly _status: ConnectionStatus) {
        _status.onStateChanged(state => {
            if (state === "Connected") this._connections++;
            for (const slot of this._slots()) this._advance(slot);
        });
    }

    add(scope: Scope, method: string, key: string | undefined, delay: number, send: () => Promise<void>): void {
        const target = nameOf(scope);
        const name = JSON.stringify([method, key]);
        let slot = this._targets.get(target)?.get(name);
        if (!slot) {
            if (this._count >= SendQueue.capacity) {
                // Too many to remember: this one leaves as any other.
                this._link.queue.send(send).catch(error => this._report(error));
                return;
            }
            const slots = this._targets.get(target) ?? new Map<string, Slot>();
            this._targets.set(target, slots);
            slot = {
                delay, underWay: 0, remove: () => {
                    if (!slots.delete(name)) return;
                    this._count--;
                    if (slots.size === 0) this._targets.delete(target);
                }
            };
            slots.set(name, slot);
            this._count++;
        }
        slot.delay = delay;
        slot.latest = slot.waiting = { send };
        this._advance(slot);
    }

    /**
     * What waits for these targets leaves now: an ordinary message does not overtake it.
     * Without waiting for the state to be Connected: SignalR may already be, and the message would then be the first one.
     */
    sendWaiting(scope: Scope): void {
        if (this._count === 0) return;
        for (const slot of this._targets.get(nameOf(scope))?.values() ?? []) this._send(slot);
    }

    /** Puts everything that waits in the queue, even without a connection: the errors then say what is lost. */
    sendAll(): void {
        for (const slot of this._slots()) this._send(slot);
    }

    private get _canSend(): boolean {
        return this._status.state === "Connected" || this._status.state === "Disconnected";
    }

    private _slots(): Slot[] {
        return [...this._targets.values()].flatMap(slots => [...slots.values()]);
    }

    private _advance(slot: Slot): void {
        // Nothing to spare: the errors are told, and the next connection starts anew.
        if (this._status.state === "Disconnected") {
            clearTimeout(slot.timer);
            slot.timer = undefined;
        }
        // One at a time: when the server is slow, calls are replaced rather than piled up.
        if (slot.timer !== undefined || slot.underWay > 0) return;
        if (!slot.waiting) {
            slot.remove();
            return;
        }
        // Else a change of state comes here again.
        if (!this._canSend) return;
        this._send(slot);
        slot.timer = setTimeout(() => {
            slot.timer = undefined;
            this._advance(slot);
        }, slot.delay);
    }

    private _send(slot: Slot): void {
        const call = slot.waiting;
        if (!call) return;
        slot.waiting = undefined;
        slot.underWay++;
        let connection = this._connections;
        // Waits for its turn when the queue is full.
        this._link.queue.send(() => {
            connection = this._connections;
            return call.send();
        }, true).catch(error => {
            const isCut = this._link.connection.state !== "Connected" || connection !== this._connections;
            if (!isCut || this._status.state === "Disconnected") this._report(error);
            else if (slot.latest === call) slot.waiting = call;
        }).then(() => {
            slot.underWay--;
            this._advance(slot);
        });
    }

    private _report(error: unknown): void {
        this._link.report(`A notification of ${this._link.contract} could not be sent.`, error);
    }
}

/** The same for the same targets, in any order. */
function nameOf(scope: Scope): string {
    return JSON.stringify([scope.Request, scope.Argument, [...new Set(scope.Arguments)].sort()]);
}
