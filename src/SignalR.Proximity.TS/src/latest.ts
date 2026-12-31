import type { HubLink, Scope } from "./link.js";
import { SendQueue } from "./queue.js";
import type { ConnectionStatus } from "./status.js";

/** A call to the hub. It is given again after a cut. */
interface Call {
    readonly send: () => Promise<void>;
    /** Of the last attempt, which may have failed because of a cut. */
    failure?: { readonly error: unknown };
    /** The connection of the last attempt. */
    connection?: number;
}

/** A call may fail a little before SignalR tells the cut that ended it. */
const timeToNoticeACut = 1000;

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
        if (slot.waiting) this._tellIfRefused(slot.waiting);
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
        for (const slot of this._targets.get(nameOf(scope))?.values() ?? []) {
            if (slot.waiting && !this._hasFailedHere(slot.waiting)) this._send(slot, slot.waiting);
        }
    }

    /** Puts everything that waits in the queue, even without a connection: the errors then say what is lost. */
    sendAll(): void {
        for (const slot of this._slots()) this._sendOrGiveUp(slot);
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
        this._sendOrGiveUp(slot);
        this._pause(slot, slot.delay);
    }

    private _pause(slot: Slot, delay: number): void {
        clearTimeout(slot.timer);
        slot.timer = setTimeout(() => {
            slot.timer = undefined;
            this._advance(slot);
        }, delay);
    }

    private _sendOrGiveUp(slot: Slot): void {
        const call = slot.waiting;
        if (!call) return;
        if (!this._hasFailedHere(call)) return this._send(slot, call);
        slot.waiting = undefined;
        this._report(call.failure!.error);
    }

    /** There was no cut since, or it is not known yet: the call would fail again. */
    private _hasFailedHere(call: Call): boolean {
        return call.failure !== undefined && call.connection === this._connections && this._status.state === "Connected";
    }

    /** A newer call replaces it, but a refusal must be told. */
    private _tellIfRefused(call: Call): void {
        if (call.failure) setTimeout(() => { if (this._hasFailedHere(call)) this._report(call.failure!.error); }, timeToNoticeACut);
    }

    private _send(slot: Slot, call: Call): void {
        slot.waiting = undefined;
        slot.underWay++;
        // Waits for its turn when the queue is full.
        this._link.queue.send(() => {
            call.connection = this._connections;
            return call.send();
        }, true).catch(error => {
            call.failure = { error };
            if (this._status.state === "Disconnected") this._report(error);
            else if (slot.latest === call) {
                slot.waiting = call;
                this._pause(slot, Math.max(slot.delay, timeToNoticeACut));
            }
            else this._tellIfRefused(call);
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
