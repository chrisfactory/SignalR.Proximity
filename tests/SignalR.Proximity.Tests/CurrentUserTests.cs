using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Proximity.Tests.Contracts;
using SignalR.Proximity.AspNetCore;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>A web application notifies whoever makes the current request.</summary>
public class CurrentUserTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task All_the_connections_of_the_caller_receive_and_no_other(bool byClaim)
    {
        await using var server = await StartAsync(byClaim);
        var (page, phone, other) = (new TextReceiver(), new TextReceiver(), new TextReceiver());
        (await server.ConnectAsync<ITestContract>("ada")).Client.Attach(page);
        (await server.ConnectAsync<ITestContract>("ada")).Client.Attach(phone);
        (await server.ConnectAsync<ITestContract>("bob")).Client.Attach(other);
        using var http = new HttpClient();

        Assert.Equal("sent", await http.GetStringAsync($"{server.Url}/notify?username=ada"));

        await Eventually.TrueAsync(() => page.Received.Length == 1 && phone.Received.Length == 1);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(["done"], page.Received);
        Assert.Equal(["done"], phone.Received);
        Assert.Empty(other.Received);
    }

    [Fact]
    public async Task The_hub_may_be_in_another_application()
    {
        await using var hubs = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        var (ada, bob) = (new TextReceiver(), new TextReceiver());
        (await hubs.ConnectAsync<ITestContract>("ada")).Client.Attach(ada);
        (await hubs.ConnectAsync<ITestContract>("bob")).Client.Attach(bob);
        await using var web = await StartAsync(byClaim: true, hubs.Url);
        using var http = new HttpClient();

        Assert.Equal("sent", await http.GetStringAsync($"{web.Url}/notify?username=ada"));

        await Eventually.TrueAsync(() => ada.Received.Length == 1);
        await Task.Delay(Eventually.Quiet);
        Assert.Empty(bob.Received);
    }

    [Fact]
    public async Task Without_a_user_it_is_an_error()
    {
        await using var server = await StartAsync(byClaim: true);
        using var http = new HttpClient();

        Assert.Contains("found no user", await http.GetStringAsync($"{server.Url}/notify"));
    }

    [Fact]
    public async Task Outside_a_request_it_is_an_error_even_for_what_a_request_left_running()
    {
        await using var server = await StartAsync(byClaim: false);
        var notifier = server.Services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>().Notifier;
        using var http = new HttpClient();

        Assert.Contains("ToUsers(user)", Assert.Throws<InvalidOperationException>(() => notifier.ToCurrentUser()).Message);

        await http.GetStringAsync($"{server.Url}/later?username=ada");
        _answered.SetResult();
        Assert.Contains("ToUsers(user)", (await Assert.ThrowsAsync<InvalidOperationException>(() => _later!.WaitAsync(TimeSpan.FromSeconds(5)))).Message);
    }

    private readonly TaskCompletionSource _answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _later;

    private Task<TestServer> StartAsync(bool byClaim, string? hubs = null) => TestServer.StartAsync(e =>
    {
        // Stands for the authentication of an application.
        if (byClaim)
            ((IApplicationBuilder)e).Use((http, next) =>
            {
                var name = http.Request.Headers["username"].FirstOrDefault() ?? http.Request.Query["username"].FirstOrDefault();
                if (name != null) http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, name)], "test"));
                return next(http);
            });
        if (hubs == null) e.MapProximity<ITestContract>();
        e.MapGet("/notify", async (IProximityEndPoint endPoint) =>
        {
            var connection = endPoint.Connect<ITestContract>();
            await connection.StartAsync();
            try
            {
                await connection.Notifier.ToCurrentUser().NotifyAndWaitAsync(t => t.Text("done"));
                return "sent";
            }
            catch (InvalidOperationException error)
            {
                return error.Message;
            }
            finally
            {
                await connection.StopAsync();
            }
        });
        e.MapGet("/later", (IProximityEndPoint endPoint) =>
        {
            var notifier = endPoint.Connect<ITestContract>().Notifier;
            _later = Task.Run(async () => { await _answered.Task; await Task.Delay(100); notifier.ToCurrentUser(); });
            return "started";
        });
    }, s =>
    {
        s.AddHttpContextAccessor();
        if (byClaim) s.AddSingleton<IUserIdProvider, DefaultUserIdProvider>();
        IServiceCollectionExtensions.AddProximity(s, (_, p) => { if (hubs == null) p.AddLocalEndPoint(); else p.AddEndPoint(hubs); });
    });
}
