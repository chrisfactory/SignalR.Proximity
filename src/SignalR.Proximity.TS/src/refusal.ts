/** The answer of a server that is there, but does not accept the connection. */
export interface ConnectionRefusal {
    /**
     * 401: the server does not know who asks. 403: it knows, and does not allow it. 404: there is no such hub.
     * Undefined when it answered with a page, such as the one to sign in.
     */
    readonly statusCode?: number;
    /** The error of the attempt. */
    readonly error: Error;
}

/** Undefined when the error is not a refusal: the server is absent, restarting or too slow. SignalR only gives the reason in the text of its error. */
export function refusalOf(error: Error | undefined): ConnectionRefusal | undefined {
    if (!error) return undefined;
    const status = /status code[^']*'(401|403|404)'/i.exec(error.message);
    if (status) return { statusCode: Number(status[1]), error };
    // A redirection to a page, which the browser has followed.
    return /negotiation.*SyntaxError/i.test(error.message) ? { error } : undefined;
}
