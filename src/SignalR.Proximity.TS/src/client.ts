import * as signalR from "@microsoft/signalr";
import { keyFor, keysOf, SignatureMap } from "./signatures";

export class ProximityConnection {
    private _connection: signalR.HubConnection;
    private _attached = new Map<object, { key: string; handler: (...args: any[]) => void }[]>();

    constructor(connection: signalR.HubConnection) {
        this._connection = connection;
    }

    /**
     * Starts the connection.
     */
    async start(): Promise<void> {
        await this._connection.start();
    }

    /**
     * Stops the connection.
     */
    async stop(): Promise<void> {
        await this._connection.stop();
    }

    /**
     * Creates a proxy for sending notifications to the server.
     * The proxy will intercept method calls and invoke them on the SignalR hub.
     * @param signatureMap Optional map of method names to their .NET signatures
     * @param scope Optional scope definition (defaults to Notify.All)
     * @returns A proxy of type TContract
     */
    createNotifier<TContract extends object>(signatureMap?: SignatureMap, scope?: ScopeDefinition): TContract {
        const connection = this._connection;
        const finalScope = scope || { Request: "Notify.All" };

        return new Proxy({} as TContract, {
            get: (target, prop) => {
                // Other names, such as the "then" looked up by await, are not calls on the contract.
                if (typeof prop === "string" && (signatureMap ? hasOwn(signatureMap, prop) : prop !== "then")) {
                    return async (...args: any[]) => {
                        const request = {
                            Scope: finalScope,
                            Argument: signatureMap ? keyFor(prop, signatureMap[prop], args.length) : prop,
                            Arguments: null
                        };
                        return connection.invoke("Interact", request, args);
                    };
                }
                return undefined;
            }
        });
    }

    /**
     * Attaches a client implementation to receive notifications from the server.
     * The implementation's methods will be registered as handlers for SignalR messages.
     * Attaching the same instance again changes nothing.
     * @param instance An object implementing TContract
     * @param signatureMap Optional map of method names to their .NET signatures
     */
    attachClient<TContract extends object>(instance: TContract, signatureMap?: SignatureMap): void {
        if (this._attached.has(instance)) return;
        const handlers: { key: string; handler: (...args: any[]) => void }[] = [];
        for (const method of signatureMap ? Object.keys(signatureMap) : methodNames(instance)) {
            if (typeof (instance as any)[method] !== "function") continue;
            const handler = (instance as any)[method].bind(instance);
            for (const key of signatureMap ? keysOf(signatureMap[method]) : [method]) {
                this._connection.on(key, handler);
                handlers.push({ key, handler });
            }
        }
        this._attached.set(instance, handlers);
    }

    /**
     * Detaches a client implementation: it no longer receives anything.
     * @param instance The object given to attachClient
     */
    detachClient(instance: object): void {
        for (const { key, handler } of this._attached.get(instance) ?? []) {
            this._connection.off(key, handler);
        }
        this._attached.delete(instance);
    }

    /**
     * Access to the underlying HubConnection.
     */
    get hubConnection(): signalR.HubConnection {
        return this._connection;
    }
}

export interface ScopeDefinition {
    Request: string;
    Argument?: string | null;
    Arguments?: string[] | null;
}

function hasOwn(target: object, name: string): boolean {
    return Object.prototype.hasOwnProperty.call(target, name);
}

/** The methods of an object and of its classes, without those every object has. */
function methodNames(instance: object): Set<string> {
    const names = new Set<string>();
    for (let level = instance; level && level !== Object.prototype; level = Object.getPrototypeOf(level)) {
        for (const name of Object.getOwnPropertyNames(level)) {
            if (name !== "constructor" && typeof (instance as any)[name] === "function") names.add(name);
        }
    }
    return names;
}
