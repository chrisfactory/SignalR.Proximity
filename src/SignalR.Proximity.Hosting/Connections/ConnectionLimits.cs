using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// Counts the connections of each user, from the request that opens one until its end.
    /// </summary>
    /// <remarks>
    /// Several requests may carry one connection, as with long polling, and its hub opens during one of them: all share one place, named by the token of the connection.
    /// </remarks>
    internal sealed class ConnectionLimits
    {
        private readonly Dictionary<string, Dictionary<string, Place>> _users = new Dictionary<string, Dictionary<string, Place>>();

        /// <summary>Whether one more connection would be accepted now.</summary>
        public bool HasRoom(string user, ProximityHubOptions limits)
        {
            lock (_users)
                return !_users.TryGetValue(user, out var places) || HasRoom(places, limits);
        }

        /// <summary>Takes a place, or shares the one that the connection already has.</summary>
        /// <returns>What gives it back, or null when there is no room.</returns>
        public IDisposable? Enter(string user, HttpContext request, ProximityHubOptions limits)
        {
            var token = TokenOf(request);
            lock (_users)
            {
                if (!_users.TryGetValue(user, out var places))
                    _users.Add(user, places = new Dictionary<string, Place>());
                if (!places.TryGetValue(token, out var place))
                {
                    if (!HasRoom(places, limits))
                        return null;
                    places.Add(token, place = new Place(limits.Contract));
                }
                place.Holders++;
                return new Holder(() => Leave(user, token, place));
            }
        }

        private static bool HasRoom(Dictionary<string, Place> places, ProximityHubOptions limits) =>
            !(places.Count >= limits.MaxConnectionsPerUser)
            && !(limits.MaxContractConnectionsPerUser is { } max && places.Values.Count(p => p.Contract == limits.Contract) >= max);

        private void Leave(string user, string token, Place place)
        {
            lock (_users)
            {
                if (--place.Holders > 0)
                    return;
                var places = _users[user];
                places.Remove(token);
                if (places.Count == 0)
                    _users.Remove(user);
            }
        }

        private static string TokenOf(HttpContext request)
        {
            if (request.Request.Query["id"].ToString() is { Length: > 0 } token)
                return token;
            // A WebSocket opened without negotiation: this request is the only one.
            if (request.Items[typeof(ConnectionLimits)] is not string own)
                request.Items[typeof(ConnectionLimits)] = own = Guid.NewGuid().ToString();
            return own;
        }

        private sealed class Place
        {
            public Place(string contract) => Contract = contract;

            public string Contract { get; }

            public int Holders { get; set; }
        }

        private sealed class Holder : IDisposable
        {
            private Action? _leave;

            public Holder(Action leave) => _leave = leave;

            public void Dispose() => System.Threading.Interlocked.Exchange(ref _leave, null)?.Invoke();
        }
    }
}
