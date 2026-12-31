extern alias generator;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using generator::SignalR.Proximity.TS.ContractGenerator;

namespace SignalR.Proximity.Tests;

/// <summary>Compiles a contract, runs the generator on it, and loads the assembly to compare both views.</summary>
internal sealed class GeneratorRun
{
    public required string TypeScript { get; init; }
    public required Assembly? Assembly { get; init; }
    public required Diagnostic[] Problems { get; init; }

    /// <summary>Compiles the source and runs the generator on it.</summary>
    /// <param name="source">C# source; "[TypeScript]" stands for the attribute that asks for a file.</param>
    public static GeneratorRun Of(string source)
    {
        var compilation = Compile(source);
        var driver = CSharpGeneratorDriver.Create(new TypeScriptContractGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        using var image = new MemoryStream();
        Assert.True(output.Emit(image).Success);
        image.Position = 0;
        var manifest = driver.GetRunResult().GeneratedTrees.Single(t => Path.GetFileName(t.FilePath) == TypeScriptContractGenerator.ManifestName).ToString();
        return new GeneratorRun
        {
            TypeScript = string.Concat(manifest.Split('\n').Where(l => l.StartsWith("//|", StringComparison.Ordinal)).Select(l => l[3..] + "\n")),
            Assembly = AssemblyLoadContext.Default.LoadFromStream(image),
            Problems = [.. diagnostics],
        };
    }

    /// <summary>Runs the generator, then again once another file has changed: tells what became of its results.</summary>
    public static IncrementalStepRunReason[] ReasonsAfter(string contract, string other, string changed)
    {
        var before = Compile(contract, other);
        var driver = CSharpGeneratorDriver.Create([new TypeScriptContractGenerator().AsSourceGenerator()], driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true)).RunGenerators(before);
        var tree = before.SyntaxTrees.Last();

        var result = driver.RunGenerators(before.ReplaceSyntaxTree(tree, Parse(changed, tree.FilePath))).GetRunResult().Results.Single();

        Assert.NotEmpty(result.TrackedOutputSteps);
        return [.. result.TrackedOutputSteps.SelectMany(s => s.Value).SelectMany(s => s.Outputs).Select(o => o.Reason)];
    }

    private static CSharpCompilation Compile(params string[] sources)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal) || Path.GetFileName(p) == "SignalR.Proximity.Core.dll")
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("contract" + Guid.NewGuid().ToString("N"),
            sources.Select((s, i) => Parse(s, i == 0 ? "Contract.cs" : $"Other{i}.cs")), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static SyntaxTree Parse(string source, string path) => CSharpSyntaxTree.ParseText(
        "#nullable enable\nusing System; using System.Collections.Generic; using SignalR.Proximity;\n"
        + source.Replace("[TypeScript]", "[ProximityTypeScriptCodeSync(\"contract.ts\")]"), path: path);
}
