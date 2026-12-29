using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>A real Kestrel server on a free local port, usable by .NET and Node clients.</summary>
public sealed class TestServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentBag<Func<Task>> _cleanup = [];

    private TestServer(WebApplication app, string url)
    {
        _app = app;
        Url = url;
    }

    public string Url { get; }
    public IServiceProvider Services => _app.Services;

    public static async Task<TestServer> StartAsync(Action<IEndpointRouteBuilder> map, Action<IServiceCollection>? services = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSignalR();
        builder.Services.AddSingleton<IUserIdProvider, QueryUserIdProvider>();
        Hosting.IServiceCollectionExtensions.AddProximity(builder.Services);
        services?.Invoke(builder.Services);
        var app = builder.Build();
        map(app);
        await app.StartAsync();
        var url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new TestServer(app, url);
    }

    /// <summary>Connects with the public .NET client.</summary>
    public async Task<IConnection<TContract>> ConnectAsync<TContract>(string? user = null, Action<IProximityEndPointBuilder>? configure = null)
    {
        var services = new ServiceCollection();
        IServiceCollectionExtensions.AddProximity(services, (_, p) => p.AddEndPoint(b =>
        {
            b.UseUrlBase(Url).UseRetryPolicy([]);
            configure?.Invoke(b);
        }));
        var provider = services.BuildServiceProvider();
        var connection = provider.GetRequiredService<IProximityEndPoint>().Connect<TContract>(o =>
        {
            if (user != null) o.Headers["username"] = user;
        });
        Assert.True(await connection.StartAsync());
        _cleanup.Add(() => connection.StopAsync());
        return connection;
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

    private sealed class QueryUserIdProvider : IUserIdProvider
    {
        public string? GetUserId(HubConnectionContext connection)
        {
            var request = connection.GetHttpContext()!.Request;
            return request.Headers.TryGetValue("username", out var header) ? header.ToString() : request.Query["username"].FirstOrDefault();
        }
    }
}
