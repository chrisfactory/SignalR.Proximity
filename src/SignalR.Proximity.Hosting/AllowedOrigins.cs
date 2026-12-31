using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;

namespace SignalR.Proximity.Hosting
{
    /// <summary>The origins whose pages may reach a contract, whatever the transport. CORS does not apply to WebSockets.</summary>
    internal sealed class AllowedOrigins
    {
        private readonly HashSet<string> _origins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public void Add(string origin) => _origins.Add(AsSentByBrowsers(origin));

        // A browser always tells the origin when it opens a WebSocket, or negotiates. Other programs do not have any, and could lie.
        public bool Accepts(HttpRequest request)
        {
            var origin = request.Headers.Origin;
            return origin.Count == 0 || (origin.Count == 1 && _origins.Contains(origin[0]!));
        }

        private static string AsSentByBrowsers(string origin)
        {
            ArgumentNullException.ThrowIfNull(origin);
            if (origin.Contains('*') || !Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Host.Length == 0
                || uri.UserInfo.Length > 0 || uri.PathAndQuery.Trim('/').Length > 0 || uri.Fragment.Length > 0)
                throw new ArgumentException($"'{origin}' is not an origin: write a scheme, a host and maybe a port, without path nor wildcard, as in https://app.example or http://localhost:5173.", nameof(origin));
            var host = uri.HostNameType == UriHostNameType.IPv6 ? uri.Host : uri.IdnHost;
            return uri.IsDefaultPort || uri.Port < 0 ? $"{uri.Scheme}://{host}" : $"{uri.Scheme}://{host}:{uri.Port}";
        }
    }
}
