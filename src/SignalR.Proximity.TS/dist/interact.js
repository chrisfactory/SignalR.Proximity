/** The only method of every hub: sends a message of a contract, or changes the groups of the connection. */
export async function interact(connection, scope, key = null, args = []) {
    await connection.invoke("Interact", { Scope: scope, Argument: key, Arguments: null }, args);
}
