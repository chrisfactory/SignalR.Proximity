namespace SignalR.Proximity.Tests;

internal static class Eventually
{
    /// <summary>Time left for an unwanted message to show up before concluding that it never will.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(300);

    public static async Task TrueAsync(Func<bool> condition, Func<string> because)
    {
        try
        {
            await TrueAsync(condition);
        }
        catch (Xunit.Sdk.XunitException)
        {
            Assert.Fail(because());
        }
    }

    public static async Task TrueAsync(Func<bool> condition, string? because = null)
    {
        var limit = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, because ?? "The expected condition was not reached in time.");
            await Task.Delay(10);
        }
    }
}
