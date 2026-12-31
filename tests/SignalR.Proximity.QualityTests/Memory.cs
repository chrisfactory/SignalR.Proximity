using Xunit.Abstractions;

namespace SignalR.Proximity.Tests;

/// <summary>Finds what is never released, from the memory that is left once a scenario is over.</summary>
internal static class Memory
{
    /// <summary>1 for a pull request, more for the long run of the week.</summary>
    public static int Scale { get; } = int.TryParse(Environment.GetEnvironmentVariable("PROXIMITY_QUALITY_SCALE"), out var scale) ? Math.Max(1, scale) : 1;

    private const int Windows = 4;

    /// <summary>
    /// The bytes that each round leaves behind. A leak grows in every window; a cache that fills or a buffer that is kept only grows in some, hence the smallest one.
    /// </summary>
    public static async Task<double> GrowthAsync(Func<Task> round, int rounds) => (await WindowsAsync(round, rounds))[0];

    /// <summary>The bytes that each round leaves behind in each window, the smallest first.</summary>
    private static async Task<double[]> WindowsAsync(Func<Task> round, int rounds)
    {
        rounds *= Scale;
        async Task<long> RunAsync()
        {
            for (var i = 0; i < rounds; i++)
                await round();
            return await SettledAsync();
        }
        await RunAsync();
        var before = await RunAsync();
        var growths = new double[Windows];
        for (var window = 0; window < Windows; window++)
        {
            var after = await RunAsync();
            growths[window] = (after - before) / (double)rounds;
            before = after;
        }
        Array.Sort(growths);
        return growths;
    }

    public static async Task AssertStableAsync(ITestOutputHelper output, Func<Task> round, int rounds, int bytes)
    {
        var growth = await GrowthAsync(round, rounds);
        output.WriteLine($"{growth:F0} bytes per round, {bytes} allowed");
        Assert.True(growth <= bytes, $"Each round leaves {growth:F0} bytes behind, {bytes} allowed.");
    }

    /// <summary>What to compare with: the smallest window would be too low, by chance, for a measure that is right.</summary>
    public static async Task<double> UsualAsync(Func<Task> round, int rounds) => Math.Max(0, (await WindowsAsync(round, rounds))[Windows / 2]);

    /// <summary>.NET and SignalR keep something of each network connection, whoever opens it: the library must not keep more.</summary>
    public static async Task AssertNoMoreThanSignalRAsync(ITestOutputHelper output, Func<Task> round, Func<Task> alone, int rounds, int bytes)
    {
        var reference = await UsualAsync(alone, rounds);
        var growth = await GrowthAsync(round, rounds);
        output.WriteLine($"{growth:F0} bytes per round, {reference:F0} for SignalR alone, {bytes} more allowed");
        Assert.True(growth <= reference + bytes, $"Each round leaves {growth:F0} bytes behind, {reference:F0} for SignalR alone.");
    }

    /// <summary>What ends in the background, such as the server side of a connection, has some time to.</summary>
    private static async Task<long> SettledAsync()
    {
        var lowest = long.MaxValue;
        for (var quiet = 0; quiet < 3; quiet++)
        {
            await Task.Delay(50);
            var now = Collect();
            if (now < lowest - 2048)
                quiet = -1;
            lowest = Math.Min(lowest, now);
        }
        return lowest;
    }

    public static long Collect()
    {
        for (var i = 0; i < 2; i++)
        {
            GC.GetTotalMemory(forceFullCollection: true);
            GC.WaitForPendingFinalizers();
        }
        return GC.GetTotalMemory(forceFullCollection: true);
    }
}
