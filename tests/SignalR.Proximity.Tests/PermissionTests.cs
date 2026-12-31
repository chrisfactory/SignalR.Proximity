using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

public class PermissionTests
{
    private static readonly string TextKey = MethodDescriptor.GetMethodKey(typeof(ITestContract).GetMethod(nameof(ITestContract.Text))!);

    public static TheoryData<string> NotifyScopes =>
    [
        "Notify.All", "Notify.All.Except", "Notify.Group", "Notify.Groups", "Notify.Group.Except", "Notify.Client",
        "Notify.Clients", "Notify.User", "Notify.Users", "Notify.Others", "Notify.Others.In.Group",
    ];

    [Theory]
    [MemberData(nameof(NotifyScopes))]
    public async Task A_receive_only_contract_refuses_clients(string scope)
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.ReceiveOnly()));
        var victim = await server.ConnectAsync<ITestContract>("victim");
        var receiver = new TextReceiver();
        victim.Client.Attach(receiver);
        await victim.Client.JoinGroupsAsync("victim");
        var raw = await server.ConnectRawAsync<ITestContract>();

        var error = await Assert.ThrowsAsync<HubException>(() => SendAsync(raw, TextKey, scope, "forged"));

        Assert.Contains("clients only receive", error.Message);
        await Task.Delay(Eventually.Quiet);
        Assert.Empty(receiver.Received);
    }

    [Fact]
    public async Task Rules_still_apply_when_the_transport_hides_the_endpoint()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.ReceiveOnly().UseGroupPolicy(_ => false)), s =>
            s.AddSingleton<IUserIdProvider, EndpointEraser>());
        var raw = await server.ConnectRawAsync<ITestContract>();
        var client = await server.ConnectAsync<ITestContract>();

        await Assert.ThrowsAsync<HubException>(() => SendAsync(raw, TextKey, "Notify.All", "forged"));
        await Assert.ThrowsAsync<HubException>(() => client.Client.JoinGroupsAsync("g"));
    }

    /// <summary>Stands for a transport that builds its own HttpContext, as a hosted SignalR service does.</summary>
    private sealed class EndpointEraser : IUserIdProvider
    {
        public string? GetUserId(HubConnectionContext connection)
        {
            connection.GetHttpContext()!.SetEndpoint(null);
            return null;
        }
    }

    [Fact]
    public async Task A_receive_only_contract_accepts_an_identified_server()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.ReceiveOnly(except: c => c.User?.Identity?.Name == "server")), s =>
        {
            s.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, HeaderAuthentication>("test", null);
            s.AddAuthorization();
        });
        var application = await server.ConnectAsync<ITestContract>("server");
        var client = await server.ConnectAsync<ITestContract>("client");
        var receiver = new TextReceiver();
        client.Client.Attach(receiver);

        await Assert.ThrowsAsync<HubException>(() => client.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("forged")));
        await application.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("real"));

        await Eventually.TrueAsync(() => receiver.Received.Length > 0);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(["real"], receiver.Received);
    }

    [Fact]
    public async Task A_method_outside_the_contract_is_refused()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        var raw = await server.ConnectRawAsync<ITestContract>();

        var unknown = await Assert.ThrowsAsync<HubException>(() => SendAsync(raw, "Void Other()", "Notify.All"));
        var arguments = await Assert.ThrowsAsync<HubException>(() => SendAsync(raw, TextKey, "Notify.All", "a", "b"));

        Assert.Contains("has no method", unknown.Message);
        Assert.Contains("2 argument(s)", arguments.Message);
    }

    [Theory]
    [InlineData(HttpTransportType.WebSockets)]
    [InlineData(HttpTransportType.ServerSentEvents)]
    [InlineData(HttpTransportType.LongPolling)]
    public async Task Rules_apply_on_every_transport(HttpTransportType transport)
    {
        HttpTransportType? used = null;
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.ReceiveOnly().UseGroupPolicy(r =>
        {
            used = r.Connection.Features.Get<Microsoft.AspNetCore.Http.Connections.Features.IHttpTransportFeature>()?.TransportType;
            return r.Group == "open";
        })));
        var client = await server.ConnectAsync<ITestContract>(configure: b => b.ConfigureHttpConnection(o => o.Transports = transport));

        await client.Client.JoinGroupsAsync("open");
        await Assert.ThrowsAsync<HubException>(() => client.Client.JoinGroupsAsync("closed"));
        await Assert.ThrowsAsync<HubException>(() => client.Notifier.ToAll().NotifyAndWaitAsync(t => t.Text("no")));
        Assert.Equal(transport, used);
    }

    [Fact]
    public async Task A_refused_group_is_not_joined_nor_are_the_others_of_the_call()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p
            .UseGroupPolicy(r => r.UserIdentifier == "alice" || r.Group == "public")));
        var alice = await server.ConnectAsync<ITestContract>("alice");
        var bob = await server.ConnectAsync<ITestContract>("bob");
        var receiver = new TextReceiver();
        bob.Client.Attach(receiver);

        await alice.Client.JoinGroupsAsync("private");
        var error = await Assert.ThrowsAsync<HubException>(() => bob.Client.JoinGroupsAsync("public", "private"));
        await alice.Notifier.ToGroups("private", "public").NotifyAndWaitAsync(t => t.Text("secret"));
        await Task.Delay(Eventually.Quiet);
        Assert.Empty(receiver.Received);

        await bob.Client.JoinGroupsAsync("public");
        await alice.Notifier.ToGroups("public").NotifyAndWaitAsync(t => t.Text("news"));
        await Eventually.TrueAsync(() => receiver.Received.Length > 0);

        Assert.Contains("'private' is not allowed", error.Message);
        Assert.Equal(["news"], receiver.Received);
    }

    [Fact]
    public async Task RequireAuthorization_can_be_chained()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>().RequireAuthorization(), s =>
        {
            s.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, HeaderAuthentication>("test", null);
            s.AddAuthorization();
        });

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => server.ConnectRawAsync<ITestContract>());
        await server.ConnectAsync<ITestContract>("alice");

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, error.StatusCode);
    }

    private static Task SendAsync(HubConnection raw, string key, string scope, params object[] args) =>
        raw.InvokeAsync("Interact", new ProximityHubRequest
        {
            Argument = key,
            Scope = new ScopeDefinitionBase { Request = scope, Argument = "victim", Arguments = ["victim"] },
        }, args);

    private sealed class HeaderAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("username", out var name))
                return Task.FromResult(AuthenticateResult.NoResult());
            var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, name!)], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(user, Scheme.Name)));
        }
    }
}
