using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    /// <summary>
    /// One call made on a contract.
    /// </summary>
    internal sealed class ContractCall
    {
        private ContractCall(string key, object?[] arguments)
        {
            Key = key;
            Arguments = arguments;
        }

        public string Key { get; }

        /// <summary>Gets the arguments, in the form SignalR carries them.</summary>
        public object?[] Arguments { get; }

        /// <summary>
        /// Runs the action on a stand-in for the contract and returns the calls it made, in order. Its own errors are thrown.
        /// </summary>
        public static Recording Record<TContract>(Action<TContract> action, Func<MethodInfo, object?[], object?[]> write)
        {
            ArgumentNullException.ThrowIfNull(action);
            // An async void method: nobody can wait for it, the calls made after its first await would be lost.
            if (action.Method.IsDefined(typeof(AsyncStateMachineAttribute), false))
                throw new ArgumentException("An asynchronous action must return a Task: nobody can wait for an async void method.", nameof(action));
            var contract = Recorder.Create<TContract>(write, out var recorder);
            action(contract);
            return recorder.GetRecording();
        }

        /// <summary>
        /// Same as <see cref="Record"/>, once the action is over.
        /// </summary>
        public static async Task<Recording> RecordAsync<TContract>(Func<TContract, Task> action, Func<MethodInfo, object?[], object?[]> write)
        {
            ArgumentNullException.ThrowIfNull(action);
            var contract = Recorder.Create<TContract>(write, out var recorder);
            await action(contract).ConfigureAwait(false);
            return recorder.GetRecording();
        }

        /// <summary>
        /// What an action has called.
        /// </summary>
        internal sealed class Recording
        {
            public Recording(IReadOnlyList<ContractCall> calls, Exception? error)
            {
                Calls = calls;
                Error = error;
            }

            public IReadOnlyList<ContractCall> Calls { get; }

            /// <summary>Gets the error of the first argument that cannot be converted. Nothing must then be sent.</summary>
            public Exception? Error { get; }
        }

        internal class Recorder : DispatchProxy
        {
            // An asynchronous action may call from several threads.
            private readonly List<ContractCall> _calls = new List<ContractCall>();
            private Func<MethodInfo, object?[], object?[]> _write = null!;
            private Exception? _error;

            public static TContract Create<TContract>(Func<MethodInfo, object?[], object?[]> write, out Recorder recorder)
            {
                var contract = DispatchProxy.Create<TContract, Recorder>();
                recorder = (Recorder)(object)contract!;
                recorder._write = write;
                return contract;
            }

            public Recording GetRecording()
            {
                lock (_calls)
                    return new Recording(_calls.ToArray(), _error);
            }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                if (targetMethod == null)
                    return null;
                if (targetMethod.IsGenericMethod)
                    throw new InvalidOperationException($"'{targetMethod}' cannot be generic to be used in a Proximity contract.");
                if (targetMethod.ReturnType != typeof(void))
                    throw new InvalidOperationException($"'{targetMethod}' must return void to be used in a Proximity contract.");
                lock (_calls)
                {
                    try
                    {
                        _calls.Add(new ContractCall(MethodDescriptor.GetMethodKey(targetMethod), _write(targetMethod, args ?? Array.Empty<object?>())));
                    }
                    catch (Exception ex)
                    {
                        _error ??= ex;
                    }
                }
                return null;
            }
        }
    }
}
