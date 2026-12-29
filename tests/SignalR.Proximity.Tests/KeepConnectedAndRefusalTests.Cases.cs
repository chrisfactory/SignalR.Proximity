using System.Diagnostics;
using Proximity.Tests.Contracts;

namespace SignalR.Proximity.Tests;

public abstract partial class KeepConnectedAndRefusalTests
{
    private void Then(string answers)
    {
        foreach (var answer in answers.Split(' ', StringSplitOptions.RemoveEmptyEntries)) _door.Next.Enqueue(answer);
    }

    /// <summary>What the server answers in turn, and the refusal told at the end: none when the client ends up connected.</summary>
    [Theory]
    [InlineData("503 503 ok", null)]
    [InlineData("hub hub ok", null)]
    [InlineData("503 hub 429 ok", null)]
    [InlineData("500 502 504 ok", null)]
    [InlineData("503 401", 401)]
    [InlineData("hub 403", 403)]
    [InlineData("503 404", 404)]
    [InlineData("hub hub 401", 401)]
    public async Task A_start_goes_on_until_an_answer_that_lasts(string answers, int? refusal)
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address);
        Then(answers);

        Assert.Equal(refusal == null, await client.StartAsync());

        Assert.Equal(answers.Split(' ').Length, _door.Asked);
        Assert.Empty(_door.Next);
        if (refusal == null)
            await ReceivesAsync(server, client);
        else
            await Eventually.TrueAsync(() => client.Refusals.Length == 1);
        Assert.Equal(refusal == null ? [] : [refusal], client.Refusals);
        await StatesAsync(client, "Connecting", refusal == null ? "Connected" : "Disconnected");
    }

    [Theory]
    [InlineData("ok", null)]
    [InlineData("503 503 ok", null)]
    [InlineData("hub ok", null)]
    [InlineData("hub hub 503 ok", null)]
    [InlineData("503 hub ok", null)]
    [InlineData("404 404 ok", null)]
    [InlineData("404 hub 404 ok", null)]
    [InlineData("401 ok", null)]
    [InlineData("401 503 ok", null)]
    [InlineData("401 hub ok", null)]
    [InlineData("401 401", 401)]
    [InlineData("401 503 401", 401)]
    [InlineData("hub 401 401", 401)]
    [InlineData("401 403", 403)]
    [InlineData("503 403", 403)]
    [InlineData("404 403", 403)]
    [InlineData("hub 403", 403)]
    public async Task A_return_goes_on_until_an_answer_that_lasts(string answers, int? refusal)
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address);
        Assert.True(await client.StartAsync());
        Then(answers);

        _door.CloseWith(null);

        await StatesAsync(client, "Connecting", "Connected", "Reconnecting", refusal == null ? "Connected" : "Disconnected");
        Assert.Equal(answers.Split(' ').Length, _door.Asked);
        if (refusal == null)
            await ReceivesAsync(server, client);
        else
            await Eventually.TrueAsync(() => client.Refusals.Length == 1);
        Assert.Equal(refusal == null ? [] : [refusal], client.Refusals);
        Assert.Equal(answers.Contains("404") ? 1 : 0, client.Logged("does not find the hub"));
        if (refusal != null)
            await NoMoreRequestAsync();
    }

    [Fact]
    public async Task A_client_comes_back_after_each_of_many_cuts()
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address);
        Assert.True(await client.StartAsync());
        for (var cut = 1; cut <= 6; cut++)
        {
            Then(cut % 3 == 0 ? "401 hub" : cut % 2 == 0 ? "503" : "");
            _door.CloseWith(null);
            await Eventually.TrueAsync(() => client.States.Length == 2 + 2 * cut, $"Cut {cut}: {string.Join(", ", client.States)}.");
            Assert.Equal("Connected", client.States.Last());
            await ReceivesAsync(server, client);
        }
        Assert.Empty(client.Refusals);
    }

    [Fact]
    public async Task A_client_cut_again_before_it_is_back_comes_back()
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address);
        Assert.True(await client.StartAsync());

        for (var i = 0; i < 8; i++)
        {
            _door.CloseWith(null);
            await Task.Delay(60);
        }

        await ConnectedAndQuietAsync(client);
        await ReceivesAsync(server, client);
    }

    [Theory]
    [InlineData("503")]
    [InlineData("404")]
    [InlineData("hub")]
    public async Task Stopping_after_a_cut_ends_the_attempts(string answer)
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address);
        Assert.True(await client.StartAsync());
        _door.Fails = answer == "hub";
        _door.CloseWith(answer == "hub" ? null : answer);
        await Eventually.TrueAsync(() => _door.Asked >= 2);

        await client.StopAsync();

        await StatesAsync(client, "Connecting", "Connected", "Reconnecting", "Disconnected");
        await NoMoreRequestAsync();
        Assert.Empty(client.Refusals);

        _door.Fails = false;
        _door.Answer = null;
        Assert.True(await client.StartAsync());
        await ReceivesAsync(server, client);
    }

    [Fact]
    public async Task Several_starts_make_one_connection()
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address);
        Then("503 503");

        Assert.All(await Task.WhenAll(client.StartAsync(), client.StartAsync(), client.StartAsync()), Assert.True);

        Assert.Equal(3, _door.Asked);
        await ReceivesAsync(server, client);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(1, client.Received);
        Assert.True(await client.StartAsync()); // already connected
        Assert.Equal(3, _door.Asked);
    }

    [Fact]
    public async Task Groups_are_joined_again_after_a_cut_but_not_after_a_refusal()
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address);
        Assert.True(await client.StartAsync());
        await client.JoinAsync("red");
        Then("503 hub 401");
        _door.CloseWith(null);
        await Eventually.TrueAsync(() => client.States.Length == 4);
        await SendToRedAsync(server);
        await Eventually.TrueAsync(() => client.Received == 1, "The group was not joined again.");

        _door.CloseWith("403");
        await Eventually.TrueAsync(() => client.Refusals.Length == 1);
        _door.Answer = null;
        Assert.True(await client.StartAsync());
        await SendToRedAsync(server);
        await Task.Delay(Eventually.Quiet);
        Assert.Equal(1, client.Received);
        await ReceivesAsync(server, client);
    }

    private static async Task SendToRedAsync(TestServer server) =>
        await (await server.ConnectAsync<ITestContract>("staff")).Notifier.ToGroups("red").NotifyAndWaitAsync(t => t.Text("red"));

    [Fact]
    public async Task A_token_that_cannot_be_obtained_after_a_cut_is_not_a_refusal()
    {
        await using var server = await StartServerAsync();
        _door.Answer = "503";
        await using var client = await OpenAsync(_address, withToken: true, badTokens: 2);
        var started = client.StartAsync();
        await Eventually.TrueAsync(() => _door.Asked >= 2);
        _door.Answer = null;

        Assert.True(await started);
        Assert.Equal(1, client.Logged("access token"));
        Assert.Empty(client.Refusals);
    }

    [Fact]
    public async Task By_default_a_hub_that_always_fails_ends_the_attempts()
    {
        await using var server = await StartServerAsync();
        _door.Fails = true;
        await using var client = await OpenAsync(_address, keepConnected: false);

        Assert.False(await client.StartAsync());

        Assert.Equal(Client.Delays.Length + 1, _door.Asked);
        await StatesAsync(client, "Connecting", "Disconnected");
        await Eventually.TrueAsync(() => client.Logged("could not be opened by its hub") == 1);
    }

    [Fact]
    public async Task By_default_an_absent_hub_ends_the_attempts_after_a_cut()
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address, keepConnected: false);
        Assert.True(await client.StartAsync());

        _door.CloseWith("503");

        await StatesAsync(client, "Connecting", "Connected", "Reconnecting", "Disconnected");
        Assert.Equal(Client.Delays.Length, _door.Asked);
        await NoMoreRequestAsync();
    }

    [Fact]
    public async Task Careless_callbacks_stop_neither_the_others_nor_the_client()
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address);
        await client.AddCarelessCallbacksAsync();
        Then("403");

        Assert.False(await client.StartAsync());
        await Eventually.TrueAsync(() => client.Refusals.Length == 1 && client.Logged("A subscriber of the connection") == 2);

        Assert.True(await client.StartAsync());
        await ReceivesAsync(server, client);
    }

    /// <summary>
    /// Anything, at any time. Once the server is well, the client is connected, and receives each message once.
    /// PROXIMITY_CHAOS_FROM, a number, plays other scenarios. A failure gives its scenario: add it to <see cref="A_scenario_ends_up_connected"/>, or replay it alone with the variable PROXIMITY_CHAOS.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public Task Whatever_happens_the_client_ends_up_connected(int seed) =>
        PlayAsync(Environment.GetEnvironmentVariable("PROXIMITY_CHAOS") is { Length: > 0 } scenario ? scenario : Invent(new Random(seed + From)), $"Seed {seed + From}");

    private static int From => int.TryParse(Environment.GetEnvironmentVariable("PROXIMITY_CHAOS_FROM"), out var from) ? from : 0;

    /// <summary>Each step is an action and the milliseconds that follow it.</summary>
    [Theory]
    [InlineData("start@200 hub@0 cut@150 hub@50")]                       // the hub fails at the return
    [InlineData("start@200 stop@0 start@0 stop@0 start@0")]              // the last call wins
    [InlineData("start@200 cut:401@150 stop@0 start@20 answer@0")]       // stopped between the two attempts of a 401
    [InlineData("answer:403@0 start@0 answer@0 start@0 cut@0 start@0")]  // refused, then well at once
    [InlineData("hub@0 start@120 stop@0 hub@0 start@0 cut@0")]           // stopped while the hub fails
    public Task A_scenario_ends_up_connected(string scenario) => PlayAsync(scenario, "Scenario");

    private static string Invent(Random random)
    {
        string[] answers = ["", "", ":503", ":404", ":401", ":403", ":page"];
        return "start@0 " + string.Join(' ', Enumerable.Range(0, 20).Select(_ =>
        {
            var answer = answers[random.Next(answers.Length)];
            var action = random.Next(5) switch { 0 => "cut" + answer, 1 => "answer" + answer, 2 => "hub", 3 => "stop", _ => "start" };
            return $"{action}@{random.Next(80)}";
        }));
    }

    private async Task PlayAsync(string scenario, string name)
    {
        await using var server = await StartServerAsync();
        await using var client = await OpenAsync(_address);
        var clock = Stopwatch.StartNew();
        var played = new List<string>();
        try
        {
            var calls = new List<Task>();
            foreach (var step in scenario.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var (action, wait) = (step.Split('@')[0], int.Parse(step.Split('@')[1]));
                var answer = action.Contains(':') ? action.Split(':')[1] : null;
                played.Add($"{clock.ElapsedMilliseconds} ms {action} ({client.States.LastOrDefault()})");
                switch (action.Split(':')[0])
                {
                    case "cut": _door.CloseWith(answer); break;
                    case "answer": _door.Answer = answer; break;
                    case "hub": _door.Fails = !_door.Fails; break; // fails, or is well again
                    case "stop": calls.Add(client.StopAsync()); break;
                    case "start": calls.Add(client.StartAsync()); break;
                    default: throw new ArgumentException($"Unknown action: {action}.");
                }
                await Task.Delay(wait);
            }

            _door.Fails = false;
            _door.Answer = null;
            await Task.WhenAll(calls).WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(Eventually.Quiet);
            Assert.True(await client.StartAsync());
            await ConnectedAndQuietAsync(client);
            var before = client.Received;
            await ReceivesAsync(server, client);
            await Task.Delay(100);
            Assert.Equal(before + 1, client.Received);
            // A connection is only ready after an attempt, which is told.
            Assert.DoesNotContain(client.States.Zip(client.States.Skip(1)), s => s is { First: "Disconnected", Second: "Connected" or "Reconnecting" });
        }
        catch (Exception ex)
        {
            Assert.Fail($"""
                {name} of {GetType().Name}: {ex.Message}
                To replay: PROXIMITY_CHAOS="{scenario}"
                Played: {string.Join(", ", played)}
                States: {string.Join(", ", client.States)}
                Refusals: {string.Join(", ", client.Refusals)}
                {ex.StackTrace}
                """);
        }
    }

    private async Task ConnectedAndQuietAsync(Client client)
    {
        await Eventually.TrueAsync(() => client.States.Last() == "Connected", string.Join(", ", client.States));
        await NoMoreRequestAsync();
        Assert.Equal("Connected", client.States.Last());
    }
}
