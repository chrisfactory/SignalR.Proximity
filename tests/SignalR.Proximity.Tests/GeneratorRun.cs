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

    /// <param name="source">C# source; "[TypeScript]" stands for the attribute that asks for a file.</param>
    public static GeneratorRun Of(string source)
    {
        var directory = Directory.CreateTempSubdirectory("proximity-");
        try
        {
            source = "#nullable enable\nusing System; using System.Collections.Generic; using SignalR.Proximity;\n"
                + source.Replace("[TypeScript]", "[ProximityTypeScriptCodeSync(\"out/contract.ts\")]");
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal) || Path.GetFileName(p) == "SignalR.Proximity.Core.dll")
                .Select(p => MetadataReference.CreateFromFile(p));
            var compilation = CSharpCompilation.Create("contract" + Guid.NewGuid().ToString("N"),
                [CSharpSyntaxTree.ParseText(source, path: Path.Combine(directory.FullName, "Contract.cs"))], references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            CSharpGeneratorDriver.Create(new TypeScriptContractGenerator())
                .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

            Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
            using var image = new MemoryStream();
            Assert.True(output.Emit(image).Success);
            image.Position = 0;
            var file = Path.Combine(directory.FullName, "out", "contract.ts");
            return new GeneratorRun
            {
                TypeScript = File.Exists(file) ? File.ReadAllText(file).ReplaceLineEndings("\n") : "",
                Assembly = AssemblyLoadContext.Default.LoadFromStream(image),
                Problems = [.. diagnostics],
            };
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
