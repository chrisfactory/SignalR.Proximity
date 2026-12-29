using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using System;

namespace SignalR.Proximity.Hosting
{
    /// <summary>Tells the registry when a request begins: before the authentication, wherever the application puts it.</summary>
    internal sealed class RequestStartFilter : IStartupFilter
    {
        private readonly ConnectionRegistry _registry;

        public RequestStartFilter(ConnectionRegistry registry) => _registry = registry;

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((HttpContext context, RequestDelegate then) =>
            {
                _registry.Began(context);
                return then(context);
            });
            next(app);
        };
    }
}
