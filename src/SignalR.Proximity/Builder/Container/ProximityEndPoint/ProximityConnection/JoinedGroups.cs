using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    /// <summary>
    /// The groups of a connection. The server forgets them when the connection is cut: this joins them again once it is back.
    /// </summary>
    internal sealed class JoinedGroups
    {
        private readonly HubConnection _connection;
        private readonly SendQueue _queue;
        private readonly HashSet<string> _names = new HashSet<string>();

        public JoinedGroups(HubConnection connection, SendQueue queue)
        {
            _connection = connection;
            _queue = queue;
        }

        // Both in the queue, so as not to overtake a notification sent before. Alone, so that the names change in the same order as on the server.
        public Task JoinAsync(string[] groups) => _queue.SendAloneAsync(async () =>
        {
            await InteractAsync(ClientScopeDefinition.JoinGroups(groups)).ConfigureAwait(false);
            lock (_names)
                _names.UnionWith(groups);
        });

        public Task QuitAsync(string[] groups) => _queue.SendAloneAsync(() =>
        {
            // First: a group that the application leaves during a cut must not come back.
            lock (_names)
                _names.ExceptWith(groups);
            return InteractAsync(ClientScopeDefinition.QuitGroups(groups));
        });

        /// <summary>Quits no group: changes nothing, but the server only answers once it can reach the connection. Every version of the server knows it.</summary>
        // Not in the queue: what waits there must not hold up the answer.
        public Task AskNothingAsync(CancellationToken cancellationToken) => InteractAsync(ClientScopeDefinition.QuitGroups(Array.Empty<string>()), cancellationToken);

        /// <summary>For a connection that starts anew: the application joins its groups itself.</summary>
        public void Forget()
        {
            lock (_names)
                _names.Clear();
        }

        /// <summary>For a connection that is back after a cut.</summary>
        // In the queue, so as to know the groups joined and quitted before.
        public Task JoinAgainAsync(CancellationToken cancellationToken) => _queue.SendAloneAsync(() =>
        {
            string[] names;
            lock (_names)
                names = _names.ToArray();
            // One by one: the server joins none of the groups of a request when it refuses one.
            return Task.WhenAll(names.Select(JoinAgainAsync));
        }, cancellationToken);

        private async Task JoinAgainAsync(string name)
        {
            try
            {
                await InteractAsync(ClientScopeDefinition.JoinGroups(new[] { name })).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Cut again: the next return joins it.
                if (_connection.State == HubConnectionState.Connected)
                    _queue.Report($"The connection of {_queue.Contract} is back, but could not join the group '{name}' again.", ex);
            }
        }

        private Task InteractAsync(ClientScopeDefinition scope, CancellationToken cancellationToken = default) =>
            _connection.InvokeAsync("Interact", new ProximityHubRequest() { Scope = scope }, Array.Empty<object>(), cancellationToken);
    }
}
