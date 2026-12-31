using System.Collections.Concurrent;
using Contracts;
using Microsoft.Extensions.DependencyInjection;
using SignalR.Proximity;

var url = args[0];
var services = new ServiceCollection();
services.AddProximity((_, p) => p.AddEndPoint(url));
var connection = services.BuildServiceProvider().GetRequiredService<IProximityEndPoint>().Connect<IChat>(o => o.Headers["username"] = "program");
var inbox = new Inbox();
connection.Client.Attach(inbox);
if (!await connection.StartAsync()) throw new Exception("Not connected.");
using var http = new HttpClient();
await http.GetStringAsync($"{url}/greet?username=program");

// The page may not be there yet: said until it answers, and a little longer for it.
var end = DateTime.UtcNow.AddSeconds(60);
for (var extra = 0; extra < 5; extra += inbox.Has(Origin.Page) ? 1 : 0)
{
    if (DateTime.UtcNow > end) throw new Exception("Nothing came from the page.");
    await connection.Notifier.ToOthers().NotifyAndWaitAsync(c => c.Say(new Message("I am a program", Origin.Program)));
    await Task.Delay(200);
}
if (!inbox.Has(Origin.Server)) throw new Exception("Nothing came from the server.");
if (inbox.Has(Origin.Program)) throw new Exception("ToOthers came back.");
await connection.StopAsync();

class Inbox : IChat
{
    private readonly ConcurrentQueue<Message> _messages = new();
    public void Say(Message message) => _messages.Enqueue(message);
    public bool Has(Origin origin) => _messages.Any(m => m.Origin == origin && m.FullText.Length > 0);
}
