using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace SignalR.Proximity
{
    /// <summary>
    /// Everything a connection sends, in the order it came.
    /// </summary>
    /// <remarks>
    /// An item starts without waiting for the answers to the previous ones: otherwise each message would cost a round trip to the server.
    /// The order holds because the connection writes its calls in the order they start, and the server runs the calls of a client one at a time
    /// (MaximumParallelInvocationsPerClient, 1 by default). An item that must see the result of the others is alone.
    /// </remarks>
    internal sealed class SendQueue
    {
        public const int Capacity = 10_000;

        /// <summary>How many items wait for their answer at the same time.</summary>
        private const int MostUnderWay = 100;

        private readonly SemaphoreSlim _free = new SemaphoreSlim(MostUnderWay);
        private readonly Channel<(Func<Task> Send, bool IsAlone)> _items = Channel.CreateBounded<(Func<Task>, bool)>(new BoundedChannelOptions(Capacity) { SingleReader = true });
        // Apart from the notifications, which a slow callback must not hold up.
        private readonly Channel<Action> _errors = Channel.CreateBounded<Action>(new BoundedChannelOptions(Capacity) { SingleReader = true });
        private readonly string _contract;
        private volatile Action<string?, Exception> _onError;
        private int _started;
        private long _done;

        /// <summary>Creates the queue of a connection.</summary>
        /// <param name="contract">The contract, named in the logs.</param>
        /// <param name="logger">The logger of the application, if it has one.</param>
        public SendQueue(Type contract, ILogger? logger)
        {
            _contract = contract.FullName ?? contract.Name;
            _onError = logger != null
                ? LogTo(logger)
                : (problem, error) => Trace.TraceError($"{problem ?? $"A notification of {_contract} could not be sent."} {error}");
        }

        /// <summary>The contract, as named in the logs.</summary>
        public string Contract => _contract;

        public void SetLogger(ILogger logger) => _onError = LogTo(logger);

        public void SetLogger(Action<Exception> onError) =>
            _onError = (problem, error) => onError(problem == null ? error : new InvalidOperationException(problem, error));

        private Action<string?, Exception> LogTo(ILogger logger) => (problem, error) =>
        {
            if (problem == null)
                logger.LogError(error, "A notification of {Contract} could not be sent.", _contract);
            else
                logger.LogError(error, "{Problem}", problem);
        };

        /// <summary>Adds an item and returns at once. Its error goes to the logger.</summary>
        public void Post(Func<Task> send)
        {
            Start();
            if (!_items.Writer.TryWrite((InCurrentContext(send), false)))
                Report(new InvalidOperationException($"The notification is not sent: {Capacity} others are already waiting."));
        }

        /// <summary>Adds an item and waits for its result. Its error goes to the caller.</summary>
        public Task SendAsync(Func<Task> send) => SendAsync(send, false, default);

        /// <summary>The same, once the previous items are over and before the next ones start.</summary>
        public Task SendAloneAsync(Func<Task> send, CancellationToken cancellationToken = default) => SendAsync(send, true, cancellationToken);

        private async Task SendAsync(Func<Task> send, bool isAlone, CancellationToken cancellationToken)
        {
            Start();
            send = InCurrentContext(send);
            var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await _items.Writer.WriteAsync((async () =>
            {
                try
                {
                    await send().ConfigureAwait(false);
                    result.SetResult();
                }
                catch (Exception ex)
                {
                    result.SetException(ex);
                }
            }, isAlone), cancellationToken).ConfigureAwait(false);
            await result.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Waits for everything added so far to be sent.</summary>
        public Task FlushAsync(CancellationToken cancellationToken) => SendAloneAsync(() => Task.CompletedTask, cancellationToken);

        /// <summary>Waits for everything added so far to be sent, and gives up once nothing has moved for a while.</summary>
        /// <exception cref="OperationCanceledException">Nothing moves any more.</exception>
        public async Task FlushAsync(TimeSpan patience)
        {
            using var giveUp = new CancellationTokenSource();
            var flush = FlushAsync(giveUp.Token);
            long done;
            do
            {
                done = Interlocked.Read(ref _done);
                await Task.WhenAny(flush, Task.Delay(patience)).ConfigureAwait(false);
            }
            while (!flush.IsCompleted && Interlocked.Read(ref _done) != done);
            giveUp.Cancel();
            await flush.ConfigureAwait(false);
        }

        /// <summary>Waits until the logger has received every error reported so far.</summary>
        public async Task FlushErrorsAsync(CancellationToken cancellationToken)
        {
            Start();
            var reported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await _errors.Writer.WriteAsync(reported.SetResult, cancellationToken).ConfigureAwait(false);
            await reported.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Gives the error of a notification to the logger, in the background and one at a time.</summary>
        public void Report(Exception error) => Report(null, error);

        /// <summary>Gives another problem of the connection to the logger, in the background and one at a time.</summary>
        public void Report(string? problem, Exception error)
        {
            Start();
            if (!_errors.Writer.TryWrite(() => _onError(problem, error)))
                Trace.TraceError($"The logger of the notifications of {_contract} is too slow to receive this error: {problem} {error}");
        }

        /// <summary>The queue sends for its callers: what they send belongs to their trace.</summary>
        internal static Func<Task> InCurrentContext(Func<Task> send)
        {
            var context = ExecutionContext.Capture();
            if (context == null)
                return send;
            return () =>
            {
                Task? sent = null;
                ExecutionContext.Run(context, _ => sent = send(), null);
                return sent!;
            };
        }

        private void Start()
        {
            // Without the context of the caller: the queue outlives the call that starts it.
            if (Volatile.Read(ref _started) == 0 && Interlocked.Exchange(ref _started, 1) == 0)
                ThreadPool.UnsafeQueueUserWorkItem(_ =>
                {
                    _ = RunAsync();
                    _ = ReportAsync();
                }, null);
        }

        private async Task ReportAsync()
        {
            await foreach (var report in _errors.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    report();
                }
                catch (Exception ex)
                {
                    Trace.TraceError($"The logger of the notifications of {_contract} failed: {ex}");
                }
            }
        }

        private async Task RunAsync()
        {
            await foreach (var (send, isAlone) in _items.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                var places = isAlone ? MostUnderWay : 1;
                for (var i = 0; i < places; i++)
                    await _free.WaitAsync().ConfigureAwait(false);
                var sent = RunAsync(send, places);
                if (isAlone)
                    await sent.ConfigureAwait(false);
            }
        }

        private async Task RunAsync(Func<Task> send, int places)
        {
            try
            {
                await send().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Report(ex);
            }
            Interlocked.Increment(ref _done);
            _free.Release(places);
        }
    }
}
