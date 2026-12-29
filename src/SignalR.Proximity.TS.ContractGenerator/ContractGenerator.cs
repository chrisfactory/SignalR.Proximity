using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;

namespace SignalR.Proximity.TS.ContractGenerator
{
    /// <summary>
    /// Generates the TypeScript files of the contracts. A generator must not write to the disk: the files are listed in
    /// a manifest, a C# source made of comments, which the WriteProximityTypeScript task reads after the compilation.
    /// </summary>
    [Generator]
    public class TypeScriptContractGenerator : IIncrementalGenerator
    {
        /// <summary>The name of the manifest.</summary>
        public const string ManifestName = "ProximityTypeScript.g.cs";

        private const string AttributeName = "SignalR.Proximity.ProximityTypeScriptCodeSyncAttribute";

        private static readonly DiagnosticDescriptor Failure = new DiagnosticDescriptor(
            "PRXGEN001", "Error generating TypeScript", "Error generating TypeScript for '{0}': {1}",
            "ProximityGenerator", DiagnosticSeverity.Error, isEnabledByDefault: true);

        /// <inheritdoc/>
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterPostInitializationOutput(ctx => ctx.AddSource("ProximityTypeScriptCodeSyncAttribute.g.cs", @"
using System;

namespace SignalR.Proximity
{
    /// <summary>
    /// Decorates an interface to generate its TypeScript contract at each build.
    /// </summary>
    [AttributeUsage(AttributeTargets.Interface, Inherited = false, AllowMultiple = false)]
    internal sealed class ProximityTypeScriptCodeSyncAttribute : Attribute
    {
        /// <summary>
        /// Gets the path of the TypeScript file, relative to the C# file.
        /// </summary>
        public string TargetPath { get; }

        /// <summary>
        /// Asks for the TypeScript of the interface.
        /// </summary>
        /// <param name=""targetPath"">The path of the TypeScript file, relative to the C# file.</param>
        public ProximityTypeScriptCodeSyncAttribute(string targetPath)
        {
            TargetPath = targetPath;
        }
    }
}"));

            var files = context.SyntaxProvider.ForAttributeWithMetadataName(
                AttributeName,
                predicate: (node, _) => node is InterfaceDeclarationSyntax,
                transform: (ctx, _) => CreateFile(ctx));

            context.RegisterSourceOutput(files, (spc, file) =>
            {
                foreach (var problem in file.Problems)
                    spc.ReportDiagnostic(problem);
            });

            var projectDirectory = context.AnalyzerConfigOptionsProvider.Select((options, _) =>
                options.GlobalOptions.TryGetValue("build_property.ProjectDir", out var directory) ? directory : "");

            // Always produced, even without any contract: the task must never read the manifest of a former compilation.
            context.RegisterSourceOutput(files.Collect().Combine(projectDirectory), (spc, source) =>
                spc.AddSource(ManifestName, WriteManifest(source.Left, source.Right)));
        }

        private static ContractFile CreateFile(GeneratorAttributeSyntaxContext context)
        {
            var contract = (INamedTypeSymbol)context.TargetSymbol;
            var target = context.Attributes[0].ConstructorArguments.FirstOrDefault().Value as string ?? "";
            var problems = new ContractProblems();
            var content = "";
            try
            {
                problems.CheckMembers(contract);
                if (!problems.HasErrors)
                    content = TypeScriptWriter.Write(contract, problems);
            }
            catch (Exception ex)
            {
                var failure = Diagnostic.Create(Failure, contract.Locations.FirstOrDefault(), contract.Name, ex.Message);
                return new ContractFile(context.TargetNode.SyntaxTree.FilePath, target, "", new[] { failure });
            }
            return new ContractFile(context.TargetNode.SyntaxTree.FilePath, target, content, problems.All.ToArray());
        }

        private static string WriteManifest(ImmutableArray<ContractFile> files, string projectDirectory)
        {
            var manifest = new StringBuilder("// TypeScript files of the Proximity contracts, written by the WriteProximityTypeScript task.\n");
            foreach (var file in files.Where(f => f.Problems.All(p => p.Severity != DiagnosticSeverity.Error)))
            {
                // Relative to the project whenever possible: this source ends up in the symbols.
                var directory = Path.GetDirectoryName(file.SourcePath) ?? "";
                var root = projectDirectory.TrimEnd('/', '\\');
                if (root.Length > 0 && (directory + "/").Replace('\\', '/').StartsWith(root.Replace('\\', '/') + "/", StringComparison.OrdinalIgnoreCase))
                    directory = directory.Substring(root.Length).TrimStart('/', '\\');
                manifest.Append("//@").Append(Path.Combine(directory, file.TargetPath).Replace('\\', '/')).Append('\n');
                foreach (var line in file.Content.TrimEnd('\n').Split('\n'))
                    manifest.Append("//|").Append(line).Append('\n');
            }
            return manifest.ToString();
        }
    }
}
