/** Undefined when the error is not a refusal: the server is absent, restarting or too slow. SignalR only gives the reason in the text of its error. */
export function refusalOf(error) {
    if (!error)
        return undefined;
    const status = /status code[^']*'(401|403|404)'/i.exec(error.message);
    if (status)
        return { statusCode: Number(status[1]), error };
    // A redirection to a page, which the browser has followed.
    return /negotiation.*SyntaxError/i.test(error.message) ? { error } : undefined;
}
