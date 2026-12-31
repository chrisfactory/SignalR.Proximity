using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.Logging;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// Receives what the servers tell each other. SignalR takes it for a connection, but there is no client behind:
    /// neither the filters, the identities nor the protocols that the application chose for its clients concern it.
    /// </summary>
    internal sealed class ServerListener : HubConnectionContext, IInvocationBinder
    {
        private readonly IReadOnlyList<IHubProtocol> _protocols;
        private readonly Type[] _parameters;
        private readonly Action<object?[]> _receive;

        /// <summary>Creates a listener.</summary>
        /// <param name="protocols">All those of the application: the message is written in the ones that its clients may speak.</param>
        /// <param name="parameters">The types of the arguments.</param>
        /// <param name="receive">What to do with the arguments.</param>
        /// <param name="loggers">The loggers of the application.</param>
        public ServerListener(IReadOnlyList<IHubProtocol> protocols, Type[] parameters, Action<object?[]> receive, ILoggerFactory loggers)
            : base(new DefaultConnectionContext(Guid.NewGuid().ToString("N")), new HubConnectionContextOptions(), loggers)
        {
            _protocols = protocols;
            _parameters = parameters;
            _receive = receive;
        }

        public override ValueTask WriteAsync(HubMessage message, CancellationToken cancellationToken = default)
        {
            if (message is not InvocationMessage invocation)
                throw new InvalidOperationException("A message between servers cannot be read.", (message as InvocationBindingFailureMessage)?.BindingFailure.SourceException);
            _receive(invocation.Arguments);
            return default;
        }

        public override ValueTask WriteAsync(SerializedHubMessage message, CancellationToken cancellationToken = default) =>
            WriteAsync(message.Message ?? Read(message), cancellationToken);

        private HubMessage Read(SerializedHubMessage message)
        {
            foreach (var protocol in _protocols)
            {
                ReadOnlySequence<byte> bytes;
                try
                {
                    bytes = new ReadOnlySequence<byte>(message.GetSerializedMessage(protocol));
                }
                catch (InvalidOperationException)
                {
                    // Not written in this one.
                    continue;
                }
                if (protocol.TryParseMessage(ref bytes, this, out var read))
                    return read;
            }
            throw new InvalidOperationException("A message between servers is in none of the protocols of this application.");
        }

        public IReadOnlyList<Type> GetParameterTypes(string methodName) => _parameters;

        public Type GetReturnType(string invocationId) => typeof(object);

        public Type GetStreamItemType(string streamId) => typeof(object);
    }
}
