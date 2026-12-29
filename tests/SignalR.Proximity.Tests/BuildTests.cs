using System.Diagnostics;

namespace SignalR.Proximity.Tests;

/// <summary>Real builds of a small project, with the props, targets and task of the package.</summary>
public sealed class BuildTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("proximity-build-").FullName;

    private string TypeScript => Path.Combine(_directory, "web", "contract.ts");

    public BuildTests()
    {
        Directory.CreateDirectory(Path.Combine(_directory, "app"));
        var package = Repository.PathOf("GeneratorPackage");
        File.WriteAllText(Path.Combine(_directory, "app", "app.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <Import Project="{package}/build/SignalR.Proximity.TS.ContractGenerator.props" />
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <ProximityTypeScriptTasksAssembly>{Repository.PathOf("TasksAssembly")}</ProximityTypeScriptTasksAssembly>
                <ProximityTypeScriptTaskFactory>TaskHostFactory</ProximityTypeScriptTaskFactory>
              </PropertyGroup>
              <ItemGroup><Analyzer Include="{Repository.PathOf("GeneratorAssembly")}" /></ItemGroup>
              <Import Project="{package}/build/SignalR.Proximity.TS.ContractGenerator.targets" />
            </Project>
            """);
        WriteContract("../web/contract.ts", "Say");
    }

    [Fact]
    public async Task The_file_follows_the_contract_whatever_happens_to_it()
    {
        await BuildAsync(succeeds: true);
        var expected = await File.ReadAllTextAsync(TypeScript);
        Assert.Contains("Say(text: string): void;", expected);

        // Nothing to compile in the next builds: the file is checked all the same.
        File.Delete(TypeScript);
        await BuildAsync(succeeds: true);
        Assert.Equal(expected, await File.ReadAllTextAsync(TypeScript));

        await File.WriteAllTextAsync(TypeScript, "edited by hand");
        Assert.Contains("PRXTS003", await BuildAsync(succeeds: false, "-p:ProximityTypeScriptVerify=true"));
        Assert.Equal("edited by hand", await File.ReadAllTextAsync(TypeScript));
        await BuildAsync(succeeds: true);
        Assert.Equal(expected, await File.ReadAllTextAsync(TypeScript));

        await File.WriteAllTextAsync(TypeScript, expected.Replace("\n", "\r\n"));
        await BuildAsync(succeeds: true, "-p:ProximityTypeScriptVerify=true");
    }

    [Fact]
    public async Task A_file_that_cannot_be_written_fails_the_build()
    {
        // The parent of the file is itself a file.
        await File.WriteAllTextAsync(Path.Combine(_directory, "web"), "");

        Assert.Contains("PRXTS002", await BuildAsync(succeeds: false));
    }

    [Fact]
    public async Task A_file_being_written_by_another_target_framework_is_waited_for()
    {
        await BuildAsync(succeeds: true);
        var project = Path.Combine(_directory, "app", "app.csproj");
        await File.WriteAllTextAsync(project, (await File.ReadAllTextAsync(project)).Replace("</Project>", """
            <Target Name="Tell" BeforeTargets="WriteProximityTypeScript"><Touch Files="../writing" AlwaysCreate="true" /></Target></Project>
            """));
        Task build;
        using (File.Open(TypeScript, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            build = BuildAsync(succeeds: true);
            while (!File.Exists(Path.Combine(_directory, "writing")) && !build.IsCompleted)
                await Task.Delay(20);
            await Task.Delay(700);
        }
        await build;
    }

    [Fact]
    public async Task A_removed_contract_does_not_come_back()
    {
        await BuildAsync(succeeds: true);
        File.Delete(TypeScript);
        await File.WriteAllTextAsync(Path.Combine(_directory, "app", "Contract.cs"), "public class Nothing { }");

        await BuildAsync(succeeds: true);

        Assert.False(File.Exists(TypeScript));
    }

    private void WriteContract(string target, string method) => File.WriteAllText(Path.Combine(_directory, "app", "Contract.cs"),
        $"[SignalR.Proximity.ProximityTypeScriptCodeSync(\"{target}\")] public interface IContract {{ void {method}(string text); }}");

    private async Task<string> BuildAsync(bool succeeds, string argument = "")
    {
        using var process = Process.Start(new ProcessStartInfo("dotnet", $"build app/app.csproj -nologo -v q -nodeReuse:false {argument}")
        {
            WorkingDirectory = _directory,
            RedirectStandardOutput = true,
        })!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(succeeds == (process.ExitCode == 0), output);
        return output;
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
