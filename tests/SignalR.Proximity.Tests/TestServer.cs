using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

public enum HubLocation
{
    /// <summary>Clients reach a real Kestrel server, on a free port.</summary>
    Remote,
    /// <summary>Clients live in the program of the hub, which has no web server at all: a network connection is impossible.</summary>
    Local,
}

/// <summary>A program that hosts hubs, and connects clients to them.</summary>
public sealed class TestServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentBag<Func<Task>> _cleanup = [];

    private readonly HubLocation _location;
    private readonly ILoggerProvider? _logs;

    private TestServer(WebApplication app, string url, HubLocation location, ILoggerProvider? logs)
    {
        _logs = logs;
        _location = location;
        _app = app;
        Url = url;
    }

    public string Url { get; }
    public IServiceProvider Services => _app.Services;

    public static async Task<TestServer> StartAsync(Action<IEndpointRouteBuilder> map, Action<IServiceCollection>? services = null, HubLocation location = HubLocation.Remote, ILoggerProvider? logs = null, string address = "http://127.0.0.1:0")
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        if (logs != null) builder.Logging.AddProvider(logs);
        builder.WebHost.UseUrls(address);
        builder.Services.AddSingleton<IStartupFilter, ClosedOnceStopping>();
        builder.Services.AddSignalR();
        builder.Services.AddSingleton<IUserIdProvider, QueryUserIdProvider>();
        Hosting.IServiceCollectionExtensions.AddProximity(builder.Services);
        if (location == HubLocation.Local)
        {
            builder.Services.AddSingleton<IServer, NoServer>();
            IServiceCollectionExtensions.AddProximity(builder.Services, (_, p) => p.AddLocalEndPoint());
        }
        services?.Invoke(builder.Services);
        var app = builder.Build();
        map(app);
        await app.StartAsync();
        var url = location == HubLocation.Local ? "" : app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new TestServer(app, url, location, logs);
    }

    /// <summary>Kestrel still accepts clients for a moment after SignalR has closed its connections: one that comes back then would keep the server for thirty seconds.</summary>
    private sealed class ClosedOnceStopping(IHostApplicationLifetime lifetime) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, following) =>
            {
                if (!lifetime.ApplicationStopping.IsCancellationRequested) return following(context);
                context.Abort();
                return Task.CompletedTask;
            });
            next(app);
        };
    }

    /// <summary>Connects with the public .NET client. Only the registration of the end point depends on the location of the hub.</summary>
    public async Task<IConnection<TContract>> ConnectAsync<TContract>(string? user = null, Action<IProximityEndPointBuilder>? configure = null)
    {
        var connection = Connect<TContract>(user, configure);
        Assert.True(await connection.StartAsync());
        return connection;
    }

    /// <summary>A connection that the test still has to start.</summary>
    public IConnection<TContract> Connect<TContract>(string? user = null, Action<IProximityEndPointBuilder>? configure = null,
        Action<Microsoft.AspNetCore.Http.Connections.Client.HttpConnectionOptions>? configureHttp = null)
    {
        var connection = GetEndPoint(configure).Connect<TContract>(o =>
        {
            if (user != null) o.Headers["username"] = user;
            configureHttp?.Invoke(o);
        });
        _cleanup.Add(() => connection.StopAsync());
        return connection;
    }

    private IProximityEndPoint GetEndPoint(Action<IProximityEndPointBuilder>? configure)
    {
        if (_location == HubLocation.Local)
            return Services.GetRequiredService<IProximityEndPoint>();
        var services = new ServiceCollection();
        if (_logs != null) services.AddLogging(l => l.AddProvider(_logs));
        IServiceCollectionExtensions.AddProximity(services, (_, p) => p.AddEndPoint(b =>
        {
            b.UseUrlBase(Url).UseRetryPolicy([]);
            configure?.Invoke(b);
        }));
        return services.BuildServiceProvider().GetRequiredService<IProximityEndPoint>();
    }

    /// <summary>Connects without the library, to send arbitrary requests and to see raw messages.</summary>
    public async Task<HubConnection> ConnectRawAsync<TContract>()
    {
        var connection = new HubConnectionBuilder().WithUrl($"{Url}/{typeof(TContract).FullName!.ToLowerInvariant()}").Build();
        await connection.StartAsync();
        _cleanup.Add(() => connection.DisposeAsync().AsTask());
        return connection;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var clean in _cleanup)
            await clean();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private sealed class NoServer : IServer
    {
        public IFeatureCollection Features { get; } = new FeatureCollection();
        public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken) where TContext : notnull => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public void Dispose() { }
    }

    private sealed class QueryUserIdProvider : IUserIdProvider
    {
        public string? GetUserId(HubConnectionContext connection)
        {
            var request = connection.GetHttpContext()!.Request;
            return request.Headers.TryGetValue("username", out var header) ? header.ToString() : request.Query["username"].FirstOrDefault();
        }
    }
}
