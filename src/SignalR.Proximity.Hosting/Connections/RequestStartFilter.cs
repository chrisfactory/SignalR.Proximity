using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using System;

namespace SignalR.Proximity.Hosting
{
    /// <summary>Notes when a request begins: before the authentication, wherever the application puts it.</summary>
    internal sealed class RequestStartFilter : IStartupFilter
    {
        private readonly RecentCuts _cuts;

        public RequestStartFilter(RecentCuts cuts) => _cuts = cuts;

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((HttpContext context, RequestDelegate then) =>
            {
                _cuts.Began(context);
                return then(context);
            });
            next(app);
        };
    }
}
