using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO.Pipelines;
using System.Threading;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// Marks, on the server side, a connection opened by this program. Only this assembly can set it: no remote client can pretend to be local.
    /// </summary>
    internal sealed class LocalParticipant : IConnectionInherentKeepAliveFeature
    {
        public static readonly LocalParticipant Instance = new LocalParticipant();

        // Memory does not break: no ping, and no timeout while a debugger holds the program.
        public bool HasInherentKeepAlive => true;
    }

    /// <summary>
    /// The client side of a connection whose server side runs in the same program.
    /// </summary>
    internal sealed class LocalConnection : DefaultConnectionContext
    {
        private readonly DefaultConnectionContext _server;

        private LocalConnection(string id, IDuplexPipe transport, DefaultConnectionContext server) : base(id)
        {
            Transport = transport;
            _server = server;
            Features.Set<IConnectionInherentKeepAliveFeature>(LocalParticipant.Instance);
        }

        public static ConnectionContext Open(IServiceProvider application, MappedHub hub, IDictionary<string, string> headers)
        {
            var toServer = new Pipe();
            var toClient = new Pipe();
            var id = Guid.NewGuid().ToString("N");
            var server = new DefaultConnectionContext(id) { Transport = new Duplex(toServer.Reader, toClient.Writer) };
            var client = new LocalConnection(id, new Duplex(toClient.Reader, toServer.Writer), server);
            var connections = application.GetRequiredService<LocalConnections>();
            // The hub must not inherit the ambient state of whoever connects, such as the current HTTP request.
            using (ExecutionContext.SuppressFlow())
                connections.Add(Task.Run(() => RunServerAsync(application, hub, headers, server, connections.Closing)));
            return client;
        }

        private static async Task RunServerAsync(IServiceProvider application, MappedHub hub, IDictionary<string, string> headers, DefaultConnectionContext server, CancellationToken closing)
        {
            Exception? error = null;
            try
            {
                await using var scope = application.CreateAsyncScope();
                // What a hub or an IUserIdProvider reads from a remote connection is there too.
                var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
                http.Request.Path = "/" + hub.Pattern.TrimStart('/'); // MapHub accepts a pattern without slash
                foreach (var header in headers)
                    http.Request.Headers[header.Key] = header.Value;
                http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(hub.Options), "local:" + hub.Pattern));
                server.User = http.User;
                server.Features.Set<IHttpContextFeature>(new HttpContextFeature { HttpContext = http });
                server.Features.Set<IConnectionInherentKeepAliveFeature>(LocalParticipant.Instance);
                server.Features.Set(LocalParticipant.Instance);

                using (closing.Register(server.Abort))
                    await hub.GetHandler(application).OnConnectedAsync(server);
            }
            catch (Exception ex)
            {
                error = ex;
                application.GetService<ILoggerFactory>()?.CreateLogger<LocalConnection>().LogError(ex, "The local connection to {Pattern} failed.", hub.Pattern);
            }
            finally
            {
                await server.Transport.Output.CompleteAsync(error);
                await server.Transport.Input.CompleteAsync(error);
                // Not disposed: Abort cancels its token later, on another thread, and nothing else needs to be released.
            }
        }

        public override async ValueTask DisposeAsync()
        {
            // The hub reads the end of the stream, runs OnDisconnectedAsync and stops, as when a remote client leaves.
            // Not awaited, since the hub itself may be the one closing the connection.
            await Transport.Output.CompleteAsync();
            await Transport.Input.CompleteAsync();
        }

        public override void Abort(ConnectionAbortedException abortReason) => _server.Abort(abortReason);

        private sealed class Duplex : IDuplexPipe
        {
            public Duplex(PipeReader input, PipeWriter output)
            {
                Input = input;
                Output = output;
            }

            public PipeReader Input { get; }

            public PipeWriter Output { get; }
        }

        private sealed class HttpContextFeature : IHttpContextFeature
        {
            public HttpContext? HttpContext { get; set; }
        }
    }
}
