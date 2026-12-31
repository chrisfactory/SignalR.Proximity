using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using SignalR.Proximity.Core;
using System;

namespace SignalR.Proximity
{
    public static partial class IProximityEndPointBuilderExtensions
    {
        /// <summary>
        /// The delays of the default retry policy, about ten minutes in all.
        /// </summary>
        public static readonly TimeSpan[] DEFAULT_RETRY_DELAYS_IN_MILLISECONDS = new TimeSpan[] { TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5) };


        /// <summary>
        /// Chooses the delays before each new attempt, at the first start and after each cut. After the last one, the connection gives up.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="reconnectDelays">The delays. None: a single attempt.</param>
        /// <returns>The builder.</returns>
        public static IProximityEndPointBuilder UseRetryPolicy(this IProximityEndPointBuilder builder, TimeSpan[] reconnectDelays)
        {
            builder.Services.AddSingleton<IRetryPolicy, RetryPolicy>(p => new RetryPolicy(reconnectDelays));
            return builder;
        }

        /// <summary>
        /// Chooses when to try again with a class of the application, at the first start and after each cut.
        /// </summary>
        /// <typeparam name="TRetryPolicy">The retry policy type.</typeparam>
        /// <param name="builder">The builder.</param>
        /// <returns>The builder.</returns>
        public static IProximityEndPointBuilder UseRetryPolicy<TRetryPolicy>(this IProximityEndPointBuilder builder)
            where TRetryPolicy : class, IRetryPolicy
        {
            builder.Services.AddSingleton<IRetryPolicy, TRetryPolicy>();
            return builder;
        }


        /// <summary>
        /// Keeps trying for as long as the server is absent, at the first start and after each cut: StartAsync then lasts until the server is there.
        /// The attempts are more and more spaced out. They end with StopAsync, or when the server refuses the connection, which OnRefused tells.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="maxDelay">The longest delay between two attempts. By default: 30 seconds.</param>
        /// <returns>The builder.</returns>
        public static IProximityEndPointBuilder KeepConnected(this IProximityEndPointBuilder builder, TimeSpan? maxDelay = null)
        {
            var delay = maxDelay ?? TimeSpan.FromSeconds(30);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(delay, TimeSpan.Zero, nameof(maxDelay));
            builder.Services.AddSingleton<IRetryPolicy>(new KeepConnectedPolicy(delay));
            return builder;
        }


        internal static IProximityEndPointBuilder UseDefaultRetryPolicy(this IProximityEndPointBuilder builder)
        {
            builder.Services.AddSingleton<IRetryPolicy, RetryPolicy>(p => new RetryPolicy(DEFAULT_RETRY_DELAYS_IN_MILLISECONDS));
            return builder;
        }
    }
}
