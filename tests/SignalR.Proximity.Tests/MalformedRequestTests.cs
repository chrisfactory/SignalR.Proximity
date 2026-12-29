using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Proximity.Tests.Contracts;
using SignalR.Proximity.Hosting;

namespace SignalR.Proximity.Tests;

/// <summary>A bad request is an error for its sender, never a danger for the server.</summary>
public class MalformedRequestTests
{
    private static readonly string TextKey = MethodDescriptor.GetMethodKey(typeof(ITestContract).GetMethod(nameof(ITestContract.Text))!);

    public static TheoryData<string?> IncompleteScopes =>
    [
        null, "", "Xyz", "Notify", "Notify.Xyz", "Client", "Client.Xyz",
        "Notify.All.Except", "Notify.Group", "Notify.Groups", "Notify.Group.Except",
        "Notify.Client", "Notify.Clients", "Notify.User", "Notify.Users", "Notify.Others.In.Group",
        "Client.Join.Groups", "Client.Quit.Groups",
    ];

    [Theory]
    [MemberData(nameof(IncompleteScopes))]
    public Task Incomplete_or_unknown_scope_is_refused(string? scope) =>
        AssertRefusedAsync(new ProximityHubRequest { Argument = TextKey, Scope = new ScopeDefinitionBase { Request = scope } });

    [Fact]
    public Task Missing_scope_is_refused() => AssertRefusedAsync(new ProximityHubRequest { Argument = TextKey });

    [Fact]
    public Task Missing_request_is_refused() => AssertRefusedAsync(null);

    [Fact]
    public Task Missing_method_is_refused() =>
        AssertRefusedAsync(new ProximityHubRequest { Scope = new ScopeDefinitionBase { Request = "Notify.All" } });

    [Fact]
    public Task Group_except_without_exclusions_is_refused() =>
        AssertRefusedAsync(new ProximityHubRequest { Argument = TextKey, Scope = new ScopeDefinitionBase { Request = "Notify.Group.Except", Argument = "g" } });

    [Fact]
    public async Task Join_returns_once_the_group_is_joined()
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>(),
            s => s.AddSingleton<HubLifetimeManager<ProximityHub<ITestContract>>, SlowGroups>());
        var client = await server.ConnectAsync<ITestContract>();
        var groups = (SlowGroups)server.Services.GetRequiredService<HubLifetimeManager<ProximityHub<ITestContract>>>();

        await client.Client.JoinGroupsAsync("a", "b");

        Assert.Equal(["a", "b"], groups.Joined);
    }

    private static async Task AssertRefusedAsync(ProximityHubRequest? request)
    {
        await using var server = await TestServer.StartAsync(e => e.MapProximity<ITestContract>());
        var raw = await server.ConnectRawAsync<ITestContract>();

        var error = await Assert.ThrowsAsync<HubException>(() => raw.InvokeAsync("Interact", request, new object[] { "x" }));

        Assert.Contains("Proximity", error.Message);
        // The same connection, and the server, still work.
        await raw.InvokeAsync("Interact", new ProximityHubRequest { Argument = TextKey, Scope = NotifierScopeDefinition.All() }, new object[] { "x" });
    }

    private sealed class SlowGroups() : DefaultHubLifetimeManager<ProximityHub<ITestContract>>(NullLogger<DefaultHubLifetimeManager<ProximityHub<ITestContract>>>.Instance)
    {
        public List<string> Joined { get; } = [];

        public override async Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            await Task.Delay(100, cancellationToken);
            await base.AddToGroupAsync(connectionId, groupName, cancellationToken);
            Joined.Add(groupName);
        }
    }
}
