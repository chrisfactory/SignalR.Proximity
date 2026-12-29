using System;
using System.IO;
using System.Net;
using System.Net.Http;

namespace SignalR.Proximity
{
    /// <summary>
    /// The answer of a server that is there, but does not accept the connection.
    /// </summary>
    public sealed class ConnectionRefusal
    {
        internal ConnectionRefusal(HttpStatusCode? statusCode, Exception error)
        {
            StatusCode = statusCode;
            Error = error;
        }

        /// <summary>
        /// Unauthorized: the server does not know who asks. Forbidden: it knows, and does not allow it. NotFound: there is no such hub.
        /// Null when it answered with a page, such as the one to sign in.
        /// </summary>
        public HttpStatusCode? StatusCode { get; }

        /// <summary>
        /// Gets the error of the attempt.
        /// </summary>
        public Exception Error { get; }

        /// <summary>Null when the error is not a refusal: the server is absent, restarting or too slow.</summary>
        internal static ConnectionRefusal? Of(Exception? error) => error switch
        {
            HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound } http => new ConnectionRefusal(http.StatusCode, http),
            // A redirection to a page, which SignalR has followed.
            InvalidDataException page when page.Message.StartsWith("Invalid negotiation response", StringComparison.Ordinal) => new ConnectionRefusal(null, page),
            _ => null
        };
    }
}
