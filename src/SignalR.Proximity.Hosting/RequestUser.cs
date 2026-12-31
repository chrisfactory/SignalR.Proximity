using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace SignalR.Proximity
{
    /// <summary>The user of a web request, as SignalR names them.</summary>
    internal static class RequestUser
    {
        public static string? Of(HttpContext request)
        {
            // The provider only reads connections: it is given one that comes from this request.
            var connection = new DefaultConnectionContext { User = request.User };
            connection.Features.Set<IHttpContextFeature>(new RequestFeature { HttpContext = request });
            var provider = request.RequestServices.GetService<IUserIdProvider>() ?? new DefaultUserIdProvider();
            return provider.GetUserId(new HubConnectionContext(connection, new HubConnectionContextOptions(), NullLoggerFactory.Instance));
        }

        private sealed class RequestFeature : IHttpContextFeature
        {
            public HttpContext? HttpContext { get; set; }
        }
    }
}
