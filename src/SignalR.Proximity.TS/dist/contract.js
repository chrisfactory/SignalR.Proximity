/** Every key a method can be received with. */
export function keysOf(signature) {
    return typeof signature === "string" ? [signature] : signature.map(s => s.key);
}
/** The key to send a method with, given the number of arguments. */
export function keyFor(method, signature, args) {
    if (typeof signature === "string")
        return signature;
    const candidates = signature.filter(s => s.args === args);
    if (candidates.length !== 1) {
        throw new Error(`${candidates.length} overloads of '${method}' take ${args} argument(s): exactly one is needed to send it.`);
    }
    return candidates[0].key;
}
