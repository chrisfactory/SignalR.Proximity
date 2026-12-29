import type { HubConnection } from "@microsoft/signalr";

/** Whom a request is about. */
export interface Scope {
    readonly Request: string;
    readonly Argument?: string;
    readonly Arguments?: readonly string[];
}

/** The only method of every hub: sends a message of a contract, or changes the groups of the connection. */
export async function interact(connection: HubConnection, scope: Scope, key: string | null = null, args: readonly unknown[] = []): Promise<void> {
    await connection.invoke("Interact", { Scope: scope, Argument: key, Arguments: null }, args);
}
