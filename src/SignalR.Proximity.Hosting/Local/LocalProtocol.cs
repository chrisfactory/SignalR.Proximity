using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// The JSON protocol of SignalR, plus the sender of each message in its headers. Remote clients cannot ask for it:
    /// only the handler of local connections knows it. They would otherwise learn who the others are.
    /// </summary>
    internal sealed class LocalProtocol : IHubProtocol
    {
        public const string ProtocolName = "proximity-local";
        private const string ConnectionHeader = "connection";
        private const string UserHeader = "user";
        private static readonly AsyncLocal<ProximitySender?> _sender = new AsyncLocal<ProximitySender?>();

        private readonly IHubProtocol _json;
        private readonly bool _isHub;

        public LocalProtocol(IHubProtocol json, bool isHub)
        {
            _json = json;
            _isHub = isHub;
        }

        /// <summary>Sets the sender of what the hub sends from the current asynchronous method.</summary>
        public static void SendAs(HubCallerContext caller) => _sender.Value = new ProximitySender(caller.ConnectionId, caller.UserIdentifier);

        public string Name => ProtocolName;

        public int Version => _json.Version;

        public TransferFormat TransferFormat => _json.TransferFormat;

        public bool IsVersionSupported(int version) => _json.IsVersionSupported(version);

        // SignalR serializes a message while it is being sent, in the context of the sender, and once per protocol.
        public ReadOnlyMemory<byte> GetMessageBytes(HubMessage message) => _json.GetMessageBytes(WithHeaders(message));

        public void WriteMessage(HubMessage message, IBufferWriter<byte> output) => _json.WriteMessage(WithHeaders(message), output);

        public bool TryParseMessage(ref ReadOnlySequence<byte> input, IInvocationBinder binder, [NotNullWhen(true)] out HubMessage? message)
        {
            if (!_json.TryParseMessage(ref input, binder, out message))
                return false;
            if (!_isHub && message is InvocationMessage { Headers: { } headers } received && headers.TryGetValue(ConnectionHeader, out var connection))
            {
                headers.TryGetValue(UserHeader, out var user);
                // MethodDescriptor takes it back before calling the contract.
                message = new InvocationMessage(received.InvocationId, received.Target, received.Arguments.Append(new ProximitySender(connection, user)).ToArray());
            }
            return true;
        }

        private HubMessage WithHeaders(HubMessage message)
        {
            if (!_isHub || _sender.Value is not { } sender || message is not InvocationMessage sent)
                return message;
            var headers = new Dictionary<string, string> { [ConnectionHeader] = sender.ConnectionId };
            if (sender.UserIdentifier != null)
                headers[UserHeader] = sender.UserIdentifier;
            return new InvocationMessage(sent.InvocationId, sent.Target, sent.Arguments, sent.StreamIds) { Headers = headers };
        }

        /// <summary>Adds what answers to the local protocol to the protocols of the application.</summary>
        internal sealed class Resolver : IHubProtocolResolver
        {
            private readonly IHubProtocolResolver _application;
            private readonly IHubProtocol? _local;

            public Resolver(IHubProtocolResolver application, IHubProtocol? local)
            {
                _application = application;
                _local = local;
            }

            public IReadOnlyList<IHubProtocol> AllProtocols => _application.AllProtocols;

            public IHubProtocol? GetProtocol(string protocolName, IReadOnlyList<string>? supportedProtocols) =>
                protocolName == ProtocolName ? _local : _application.GetProtocol(protocolName, supportedProtocols);
        }
    }
}
