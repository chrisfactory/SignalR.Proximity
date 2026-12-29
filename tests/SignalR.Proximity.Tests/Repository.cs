using System.Reflection;

namespace SignalR.Proximity.Tests;

/// <summary>Paths written in the test assembly when it is built.</summary>
internal static class Repository
{
    public static string PathOf(string name) => Path.GetFullPath(
        typeof(Repository).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == name).Value!.Replace('\\', '/'));
}
