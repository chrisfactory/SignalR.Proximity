using System.Security.Claims;
using Contracts;
using SignalR.Proximity;
using SignalR.Proximity.Hosting;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Services.AddSignalR();
builder.Services.AddProximity();
builder.Services.AddProximity((_, p) => p.AddLocalEndPoint());
builder.Services.AddHttpContextAccessor();
var app = builder.Build();

// Stands for an authentication.
app.Use((context, next) =>
{
    var name = context.Request.Query["username"].FirstOrDefault() ?? context.Request.Headers["username"].FirstOrDefault();
    if (name != null)
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, name)], "test"));
    return next(context);
});
app.MapProximity<IChat>();
app.MapGet("/greet", async (IProximityEndPoint endPoint) =>
{
    var connection = endPoint.Connect<IChat>();
    await connection.StartAsync();
    await connection.Notifier.ToCurrentUser().NotifyAndWaitAsync(c => c.Say(new Message("hello", Origin.Server)));
    await connection.StopAsync();
});
await app.StartAsync();
Console.WriteLine(app.Urls.First());
await app.WaitForShutdownAsync();
