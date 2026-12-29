using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Collections.Generic;
using System.Linq;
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

        // Both in the queue, so as not to overtake a notification sent before.
        public Task JoinAsync(string[] groups) => _queue.SendAsync(async () =>
        {
            await InteractAsync(ClientScopeDefinition.JoinGroups(groups)).ConfigureAwait(false);
            lock (_names)
                _names.UnionWith(groups);
        });

        public Task QuitAsync(string[] groups) => _queue.SendAsync(() =>
        {
            // First: a group that the application leaves during a cut must not come back.
            lock (_names)
                _names.ExceptWith(groups);
            return InteractAsync(ClientScopeDefinition.QuitGroups(groups));
        });

        /// <summary>For a connection that starts anew: the application joins its groups itself.</summary>
        public void Forget()
        {
            lock (_names)
                _names.Clear();
        }

        /// <summary>For a connection that is back after a cut.</summary>
        // In the queue, so as to know the groups joined and quitted before.
        public Task JoinAgainAsync() => _queue.SendAsync(() =>
        {
            string[] names;
            lock (_names)
                names = _names.ToArray();
            // One by one: the server joins none of the groups of a request when it refuses one.
            return Task.WhenAll(names.Select(JoinAgainAsync));
        });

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
                    _queue.Report(new InvalidOperationException($"The connection came back after a cut, but could not join the group '{name}' again.", ex));
            }
        }

        private Task InteractAsync(ClientScopeDefinition scope) =>
            _connection.InvokeAsync("Interact", new ProximityHubRequest() { Scope = scope }, Array.Empty<object>());
    }
}
