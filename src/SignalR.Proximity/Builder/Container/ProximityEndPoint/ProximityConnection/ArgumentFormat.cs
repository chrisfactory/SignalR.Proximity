using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace SignalR.Proximity
{
    /// <summary>
    /// How the arguments of a contract cross SignalR. With its JSON protocol, in the JSON form of the contract.
    /// With another protocol, such as MessagePack, untouched: that protocol has its own form.
    /// </summary>
    internal sealed class ArgumentFormat
    {
        private bool _isJson = true;
        private bool _nameEnums;

        public void UseProtocol(IHubProtocol protocol)
        {
            _isJson = false;
            _nameEnums = EnumProbe.ReadsNames(protocol);
        }

        public object?[] Write<TContract>(MethodInfo method, object?[] arguments)
        {
            if (_isJson)
                return ContractJson<TContract>.Write(method, arguments);
            return _nameEnums ? Array.ConvertAll(arguments, a => a is Enum value ? value.ToString() : a) : arguments;
        }

        /// <summary>Gets the types SignalR must read.</summary>
        public Type[] GetTypes(MethodInfo method) =>
            method.GetParameters().Select(p => _isJson ? typeof(JsonElement) : p.ParameterType).ToArray();

        /// <summary>Reads what was received. There may be more than the arguments of the method.</summary>
        public object?[] Read<TContract>(MethodInfo method, object?[] arguments) =>
            _isJson ? ContractJson<TContract>.Read(method, arguments) : arguments.Take(method.GetParameters().Length).ToArray();

        /// <summary>
        /// The MessagePack of SignalR writes an argument that is an enum as a number, but reads a name: the message would be lost.
        /// It depends on the options of the application, hence the question to the protocol itself.
        /// </summary>
        private sealed class EnumProbe : IInvocationBinder
        {
            private enum Letter { A, B }

            public static bool ReadsNames(IHubProtocol protocol)
            {
                try
                {
                    var bytes = new ReadOnlySequence<byte>(protocol.GetMessageBytes(new InvocationMessage("probe", new object?[] { nameof(Letter.B) })));
                    return protocol.TryParseMessage(ref bytes, new EnumProbe(), out var message)
                        && message is InvocationMessage { Arguments: { Length: 1 } arguments } && arguments[0] is Letter.B;
                }
                catch (Exception)
                {
                    return false;
                }
            }

            public IReadOnlyList<Type> GetParameterTypes(string methodName) => new[] { typeof(Letter) };
            public Type GetReturnType(string invocationId) => typeof(object);
            public Type GetStreamItemType(string streamId) => typeof(object);
        }
    }
}
