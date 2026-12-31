using System.Net;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Matching;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>AllowOrigins and CloseWhenSessionExpires.</summary>
public class OriginAndExpirationTests
{
    private const string Allowed = "https://app.example";
    private const string Foreign = "https://foreign.test";
    private static readonly TimeSpan[] Retry = [.. Enumerable.Repeat(TimeSpan.FromMilliseconds(100), 100)];

    public static TheoryData<HttpTransportType> Transports => [HttpTransportType.WebSockets, HttpTransportType.ServerSentEvents, HttpTransportType.LongPolling];

    private static string Path<T>() => "/" + typeof(T).FullName!.ToLowerInvariant();

    public interface IUnrestricted { void Ping(); }

    // ---- origins

    [Fact]
    public async Task A_foreign_origin_is_refused_at_every_step_of_every_transport()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.AllowOrigins(Allowed)));
        using var http = new HttpClient();
        var url = server.Url + Path<ITestContract>();

        async Task<HttpResponseMessage> SendAsync(HttpMethod method, string address, string origin, string accept = "*/*")
        {
            using var request = new HttpRequestMessage(method, address);
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Accept", accept);
            if (method == HttpMethod.Post) request.Content = new StringContent("");
            return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        }
        async Task<string> NegotiateAsync()
        {
            using var answer = await SendAsync(HttpMethod.Post, url + "/negotiate?negotiateVersion=1", Allowed);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            return JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement.GetProperty("connectionToken").GetString()!;
        }

        using (var negotiation = await SendAsync(HttpMethod.Post, url + "/negotiate?negotiateVersion=1", Foreign))
        {
            Assert.Equal(HttpStatusCode.Forbidden, negotiation.StatusCode);
            Assert.Contains("AllowOrigins", await negotiation.Content.ReadAsStringAsync());
        }

        // Even with the token of a connection that an allowed page has negotiated.
        var id = await NegotiateAsync();
        foreach (var (method, accept) in new[] { (HttpMethod.Get, "text/event-stream"), (HttpMethod.Get, "*/*"), (HttpMethod.Post, "*/*"), (HttpMethod.Delete, "*/*") })
        {
            using var answer = await SendAsync(method, $"{url}?id={id}", Foreign, accept);
            Assert.True(answer.StatusCode == HttpStatusCode.Forbidden, $"{method} {accept}: {answer.StatusCode}");
        }
        foreach (var address in new[] { url, $"{url}?id={id}" })   // without and with a negotiation
            Assert.Equal(HttpStatusCode.Forbidden, await OpenWebSocketAsync(address, Foreign));

        // None of that has harmed the connection of the allowed page.
        using var stream = await SendAsync(HttpMethod.Get, $"{url}?id={id}", Allowed, "text/event-stream");
        Assert.Equal(HttpStatusCode.OK, stream.StatusCode);
    }

    private static async Task<HttpStatusCode> OpenWebSocketAsync(string url, params string[] origins)
    {
        using var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        foreach (var origin in origins) socket.Options.SetRequestHeader("Origin", origin);
        try { await socket.ConnectAsync(new Uri(url.Replace("http://", "ws://")), CancellationToken.None); }
        catch (WebSocketException) { }
        return socket.HttpStatusCode;
    }

    [Theory]
    [MemberData(nameof(Transports))]
    public async Task A_client_learns_that_its_origin_is_refused(HttpTransportType transport)
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.AllowOrigins(Allowed)));
        var refusals = new System.Collections.Concurrent.ConcurrentQueue<int?>();
        var foreign = server.Connect<ITestContract>("eve", b => b.KeepConnected(), o => { o.Transports = transport; o.Headers["Origin"] = Foreign; });
        foreign.OnRefused(r => refusals.Enqueue((int?)r.StatusCode));
        var page = server.Connect<ITestContract>("ada", null, o => { o.Transports = transport; o.Headers["Origin"] = Allowed; });
        var receiver = new TextReceiver();
        page.Client.Attach(receiver);

        Assert.False(await foreign.StartAsync());
        Assert.True(await page.StartAsync());
        await page.Notifier.ToAll().NotifyAndWaitAsync(c => c.Text("hello"));

        await Eventually.TrueAsync(() => receiver.Received is ["hello"]);
        await Eventually.TrueAsync(() => !refusals.IsEmpty);   // told in the background
        Assert.Equal([403], refusals);
    }

    [Theory]
    [InlineData("https://app.example", "https://app.example", true)]
    [InlineData("https://APP.example/", "https://app.example", true)]
    [InlineData("https://app.example:443", "https://app.example", true)]
    [InlineData("http://localhost:5173", "http://localhost:5173", true)]
    [InlineData("http://[::1]:5173", "http://[::1]:5173", true)]
    [InlineData("https://élan.example", "https://xn--lan-9la.example", true)]
    [InlineData("tauri://localhost", "tauri://localhost", true)]
    [InlineData("https://app.example", "http://app.example", false)]
    [InlineData("https://app.example", "https://app.example:8443", false)]
    [InlineData("http://localhost:5173", "http://localhost:5174", false)]
    [InlineData("https://app.example", "https://evil.app.example", false)]
    [InlineData("https://app.example", "https://app.example.evil.test", false)]
    [InlineData("https://app.example", "https://app.example@evil.test", false)]
    [InlineData("https://app.example", "null", false)]
    [InlineData("https://app.example", "", false)]
    public async Task Only_the_very_same_origin_is_accepted(string allowed, string origin, bool accepted)
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.AllowOrigins(allowed)));

        Assert.Equal(accepted ? HttpStatusCode.SwitchingProtocols : HttpStatusCode.Forbidden, await OpenWebSocketAsync(server.Url + Path<ITestContract>(), origin));
    }

    [Fact]
    public async Task Several_calls_add_up_and_each_contract_has_its_own_origins()
    {
        await using var server = await TestServer.StartAsync(e =>
        {
            e.MapProximity<ITestContract>(p => p.AllowOrigins(Allowed, "https://two.example").AllowOrigins("https://three.example"));
            e.MapProximity<IUnrestricted>();
        });
        var url = server.Url + Path<ITestContract>();

        foreach (var origin in new[] { Allowed, "https://two.example", "https://three.example" })
            Assert.Equal(HttpStatusCode.SwitchingProtocols, await OpenWebSocketAsync(url, origin));
        Assert.Equal(HttpStatusCode.Forbidden, await OpenWebSocketAsync(url, Foreign));
        // Without the call nothing changes, and a program without origin is not concerned.
        Assert.Equal(HttpStatusCode.SwitchingProtocols, await OpenWebSocketAsync(server.Url + Path<IUnrestricted>(), Foreign));
        Assert.Equal(HttpStatusCode.SwitchingProtocols, await OpenWebSocketAsync(url));
    }

    /// <summary>Azure SignalR answers the negotiation itself: its SDK replaces the endpoint this way, and only keeps the metadata.</summary>
    [Fact]
    public async Task A_negotiation_replaced_while_routing_is_still_guarded()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.AllowOrigins(Allowed)), s =>
            s.AddSingleton<MatcherPolicy, HostedNegotiation>());
        using var http = new HttpClient();

        foreach (var (origin, expected) in new[] { (Allowed, HttpStatusCode.OK), (Foreign, HttpStatusCode.Forbidden) })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, server.Url + Path<ITestContract>() + "/negotiate");
            request.Headers.Add("Origin", origin);
            using var answer = await http.SendAsync(request);
            Assert.Equal(expected, answer.StatusCode);
            Assert.Equal(origin == Allowed, (await answer.Content.ReadAsStringAsync()).Contains("hosted"));
        }
    }

    [Fact]
    public async Task An_endpoint_chosen_by_another_policy_is_still_guarded()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.AllowOrigins(Allowed)), s =>
            s.AddSingleton<MatcherPolicy, ChoosesFirst>());
        var url = server.Url + Path<ITestContract>();

        Assert.Equal(HttpStatusCode.Forbidden, await OpenWebSocketAsync(url, Foreign));
        Assert.Equal(HttpStatusCode.SwitchingProtocols, await OpenWebSocketAsync(url, Allowed));
    }

    /// <summary>The routing stops there: the policies that follow are not called.</summary>
    private sealed class ChoosesFirst : MatcherPolicy, IEndpointSelectorPolicy
    {
        public override int Order => 0;
        public bool AppliesToEndpoints(IReadOnlyList<Endpoint> endpoints) => true;
        public Task ApplyAsync(HttpContext httpContext, CandidateSet candidates)
        {
            httpContext.SetEndpoint(candidates[0].Endpoint);
            return Task.CompletedTask;
        }
    }

    private sealed class HostedNegotiation : MatcherPolicy, IEndpointSelectorPolicy
    {
        public override int Order => 1;
        public bool AppliesToEndpoints(IReadOnlyList<Endpoint> endpoints) => endpoints.Any(e => e.Metadata.GetMetadata<NegotiateMetadata>() != null);
        public Task ApplyAsync(HttpContext httpContext, CandidateSet candidates)
        {
            for (var i = 0; i < candidates.Count; i++)
                candidates.ReplaceEndpoint(i, new Endpoint(c => c.Response.WriteAsync("hosted"), candidates[i].Endpoint.Metadata, "hosted"), candidates[i].Values);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task The_hubs_about_the_connections_can_be_restricted_too()
    {
        await using var server = await TestServer.StartAsync(e =>
        {
            e.MapProximityMonitoring(p => p.AllowOrigins(Allowed)).AllowAnonymous();
            e.MapProximityManagement(configureOptions: p => p.AllowOrigins(Allowed)).AllowAnonymous();
        });

        foreach (var path in new[] { Path<IProximityMonitoring>(), Path<IProximityManagement>() })
            Assert.Equal(HttpStatusCode.Forbidden, await OpenWebSocketAsync(server.Url + path, Foreign));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("https://*.example")]
    [InlineData("app.example")]
    [InlineData("localhost:5173")]
    [InlineData("https://app.example/page")]
    [InlineData("https://app.example?a=b")]
    [InlineData("https://app.example#a")]
    [InlineData("https://ada@app.example")]
    [InlineData("null")]
    [InlineData("")]
    public async Task What_is_not_an_origin_is_refused_when_the_server_starts(string origin)
    {
        var error = await Assert.ThrowsAsync<ArgumentException>(() => TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.AllowOrigins(Allowed, origin))));

        Assert.Contains($"'{origin}' is not an origin", error.Message);
    }

    [Fact]
    public async Task An_empty_list_never_means_everyone()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.AllowOrigins())));
        await Assert.ThrowsAsync<ArgumentNullException>(() => TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.AllowOrigins(null!))));
        await Assert.ThrowsAsync<ArgumentNullException>(() => TestServer.StartAsync(e => e.MapProximity<ITestContract>(p => p.AllowOrigins([null!]))));
    }

    // ---- expiration

    /// <summary>The sessions of the application: one expiration for everybody.</summary>
    private sealed class Sessions
    {
        private long _expires = In(600).UtcTicks;   // short only once the server is there
        public DateTimeOffset Expires { get => new(Interlocked.Read(ref _expires), TimeSpan.Zero); set => Interlocked.Exchange(ref _expires, value.UtcTicks); }
        public bool TellExpiration { get; init; } = true;
        /// <summary>Goes on accepting an expired session, as JwtBearer does for five minutes.</summary>
        public bool Tolerant { get; init; }
    }

    private sealed class SessionAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, Sessions sessions)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var expires = sessions.Expires;
            if (expires <= DateTimeOffset.UtcNow && !sessions.Tolerant)
                return Task.FromResult(AuthenticateResult.Fail("expired"));
            var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "ada")], Scheme.Name));
            var properties = new AuthenticationProperties { ExpiresUtc = sessions.TellExpiration ? expires : null };
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(user, properties, Scheme.Name)));
        }
    }

    private static Task<TestServer> StartAsync(Sessions sessions, Action<IProximityHubBuilder>? configure = null) =>
        TestServer.StartAsync(e => e.MapProximity<ITestContract>(configure).RequireAuthorization(), s =>
        {
            s.AddSingleton(sessions);
            s.AddAuthentication("session").AddScheme<AuthenticationSchemeOptions, SessionAuthentication>("session", null);
            s.AddAuthorization();
            IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint());
        });

    private static DateTimeOffset In(double seconds) => DateTimeOffset.UtcNow.AddSeconds(seconds);

    /// <summary>The program of the hub, which writes to everybody.</summary>
    private static async Task<IConnection<ITestContract>> ProgramAsync(TestServer server)
    {
        var program = server.Services.GetRequiredService<IProximityEndPoint>().Connect<ITestContract>();
        Assert.True(await program.StartAsync());
        return program;
    }

    public static TheoryData<HttpTransportType, bool> TransportsAndTolerance => new()
    {
        { HttpTransportType.WebSockets, false }, { HttpTransportType.ServerSentEvents, false }, { HttpTransportType.LongPolling, false },
        { HttpTransportType.WebSockets, true }, { HttpTransportType.ServerSentEvents, true }, { HttpTransportType.LongPolling, true },
    };

    [Theory]
    [MemberData(nameof(TransportsAndTolerance))]
    public async Task A_connection_ends_with_its_session(HttpTransportType transport, bool tolerant)
    {
        var sessions = new Sessions { Tolerant = tolerant };
        await using var server = await StartAsync(sessions, p => p.CloseWhenSessionExpires());
        var program = await ProgramAsync(server);
        var refusals = new List<int?>();
        var receiver = new TextReceiver();
        var client = server.Connect<ITestContract>("ada", b => b.KeepConnected(TimeSpan.FromMilliseconds(100)), o => o.Transports = transport);
        client.OnRefused(r => { lock (refusals) refusals.Add((int?)r.StatusCode); });
        client.Client.Attach(receiver);
        sessions.Expires = In(2);
        Assert.True(await client.StartAsync());
        await program.Notifier.ToAll().NotifyAndWaitAsync(c => c.Text("before"));
        await Eventually.TrueAsync(() => receiver.Received is ["before"]);

        await Eventually.TrueAsync(() => { lock (refusals) return refusals.Count == 1; });
        await program.Notifier.ToAll().NotifyAndWaitAsync(c => c.Text("after"));
        await Task.Delay(Eventually.Quiet);

        Assert.Equal([401], refusals);
        Assert.Equal(HubConnectionState.Disconnected, client.State);
        Assert.Equal(["before"], receiver.Received);
        Assert.Equal(HubConnectionState.Connected, program.State);   // the program has no session
    }

    [Theory]
    [MemberData(nameof(Transports))]
    public async Task A_client_comes_back_when_its_session_was_renewed(HttpTransportType transport)
    {
        var sessions = new Sessions();
        await using var server = await StartAsync(sessions, p => p.CloseWhenSessionExpires());
        var program = await ProgramAsync(server);
        var receiver = new TextReceiver();
        var client = server.Connect<ITestContract>("ada", b => b.UseRetryPolicy(Retry), o => o.Transports = transport);
        client.Client.Attach(receiver);
        sessions.Expires = In(2);
        Assert.True(await client.StartAsync());
        await client.Client.JoinGroupsAsync("red");
        var first = client.ConnectionId;

        sessions.Expires = In(600);
        if (transport == HttpTransportType.LongPolling)
            await Task.Delay(TimeSpan.FromSeconds(4));   // each poll tells the new expiration: there may be nothing to come back from
        else
            await Eventually.TrueAsync(() => client.State == HubConnectionState.Connected && client.ConnectionId != first);
        await Eventually.TrueAsync(() => client.State == HubConnectionState.Connected);
        await program.Notifier.ToGroups("red").NotifyAndWaitAsync(c => c.Text("again"));

        await Eventually.TrueAsync(() => receiver.Received is ["again"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_page_follows_its_session(bool renewed)
    {
        var sessions = new Sessions();
        await using var server = await StartAsync(sessions, p => p.CloseWhenSessionExpires());
        var program = await ProgramAsync(server);
        await using var page = await NodeClient.StartAsync(server.Url, keepConnected: true, waits: true);
        sessions.Expires = In(2);
        await page.GetAsync("start");
        await Eventually.TrueAsync(() => page.Named("connected").Length == 1);

        if (renewed)
        {
            sessions.Expires = In(600);
            await Eventually.TrueAsync(() => page.Named("connected").Length == 2);
            await program.Notifier.ToAll().NotifyAndWaitAsync(c => c.Text("again"));
            await Eventually.TrueAsync(() => page.Received.Length == 1);
            Assert.Empty(page.Named("refused"));
        }
        else
        {
            await Eventually.TrueAsync(() => page.Named("refused").Length == 1);
            await program.Notifier.ToAll().NotifyAndWaitAsync(c => c.Text("after"));
            await Task.Delay(Eventually.Quiet);
            Assert.Equal(401, page.Named("refused")[0].GetProperty("statusCode").GetInt32());
            Assert.Equal("Disconnected", await page.GetAsync("state"));
            Assert.Empty(page.Received);
        }
    }

    [Theory]
    [InlineData("anonymous", true)]
    [InlineData("nothing", true)]
    [InlineData("fallback", false)]   // required for every endpoint of the application
    public async Task An_expired_session_only_matters_where_a_user_is_needed(string authorization, bool accepted)
    {
        var sessions = new Sessions { Tolerant = true, Expires = In(-1) };
        await using var server = await TestServer.StartAsync(e =>
        {
            var hub = e.MapProximity<ITestContract>(p => p.CloseWhenSessionExpires().ReceiveOnly(except: c => c.User?.Identity?.IsAuthenticated == true));
            if (authorization == "anonymous") hub.RequireAuthorization().AllowAnonymous();
        }, s =>
        {
            s.AddSingleton(sessions);
            s.AddAuthentication("session").AddScheme<AuthenticationSchemeOptions, SessionAuthentication>("session", null);
            s.AddAuthorization(o => { if (authorization == "fallback") o.FallbackPolicy = o.DefaultPolicy; });
        });
        var client = server.Connect<ITestContract>("ada", b => b.KeepConnected(TimeSpan.FromMilliseconds(100)));
        var refusals = new System.Collections.Concurrent.ConcurrentQueue<int?>();
        client.OnRefused(r => refusals.Enqueue((int?)r.StatusCode));

        Assert.Equal(accepted, await client.StartAsync());

        if (!accepted)
        {
            await Eventually.TrueAsync(() => !refusals.IsEmpty);   // told in the background
            Assert.Equal([401], refusals);
            return;
        }
        var id = client.ConnectionId;
        await Task.Delay(TimeSpan.FromSeconds(2.5));   // it is not closed a moment later
        Assert.Equal(id, client.ConnectionId);
        Assert.Empty(refusals);
        // It has lost its identity.
        await Assert.ThrowsAsync<Microsoft.AspNetCore.SignalR.HubException>(() => client.Notifier.ToAll().NotifyAndWaitAsync(c => c.Text("forged")));
    }

    [Theory]
    [InlineData(false, true)]   // the default of ASP.NET Core
    [InlineData(true, false)]   // an authentication that never tells when it expires
    public async Task Otherwise_a_connection_outlives_its_session(bool closes, bool tellExpiration)
    {
        var sessions = new Sessions { TellExpiration = tellExpiration };
        await using var server = await StartAsync(sessions, p => { if (closes) p.CloseWhenSessionExpires(); });
        var program = await ProgramAsync(server);
        var receiver = new TextReceiver();
        sessions.Expires = In(1.5);
        var client = await server.ConnectAsync<ITestContract>("ada");
        client.Client.Attach(receiver);

        await Task.Delay(TimeSpan.FromSeconds(4));   // the server looks at the expirations every second
        await program.Notifier.ToAll().NotifyAndWaitAsync(c => c.Text("after"));

        await Eventually.TrueAsync(() => receiver.Received is ["after"]);
    }

    /// <summary>The example of the documentation, with the cookies of ASP.NET Core.</summary>
    [Fact]
    public async Task Everything_together_with_a_cookie()
    {
        await using var server = await TestServer.StartAsync(e =>
        {
            e.MapGet("/login", (HttpContext c) => c.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "ada")], "Cookies"))));
            e.MapProximity<ITestContract>(p => p.ReceiveOnly().AllowOrigins(Allowed).CloseWhenSessionExpires()).RequireAuthorization();
        }, s =>
        {
            s.AddAuthentication("Cookies").AddCookie("Cookies", o =>
            {
                o.ExpireTimeSpan = TimeSpan.FromSeconds(3);
                o.SlidingExpiration = false;
                o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
            });
            s.AddAuthorization();
            IServiceCollectionExtensions.AddProximity(s, (_, p) => p.AddLocalEndPoint());
        });
        var program = await ProgramAsync(server);
        var cookies = new CookieContainer();
        using var browser = new HttpClient(new HttpClientHandler { CookieContainer = cookies });
        await browser.GetAsync($"{server.Url}/login");
        IConnection<ITestContract> Page(string origin) => server.Connect<ITestContract>(null, b => b.KeepConnected(TimeSpan.FromMilliseconds(100)), o => { o.Cookies = cookies; o.Headers["Origin"] = origin; });
        var receiver = new TextReceiver();
        var page = Page(Allowed);
        page.Client.Attach(receiver);
        var refused = new List<int?>();
        page.OnRefused(r => { lock (refused) refused.Add((int?)r.StatusCode); });

        Assert.False(await Page(Foreign).StartAsync());   // the cookie is valid, not the origin
        Assert.True(await page.StartAsync());
        await program.Notifier.ToAll().NotifyAndWaitAsync(c => c.Text("before"));
        await Eventually.TrueAsync(() => receiver.Received is ["before"]);

        await Eventually.TrueAsync(() => { lock (refused) return refused is [401]; });
        await program.Notifier.ToAll().NotifyAndWaitAsync(c => c.Text("after"));
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(["before"], receiver.Received);
    }
}
