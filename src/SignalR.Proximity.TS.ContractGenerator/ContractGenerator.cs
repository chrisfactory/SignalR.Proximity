using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SignalR.Proximity.TS.ContractGenerator
{
    [Generator]
    public class TypeScriptContractGenerator : IIncrementalGenerator
    {
        private const string AttributeName = "SignalR.Proximity.ProximityTypeScriptCodeSyncAttribute";

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            // 0. Inject Attribute
            context.RegisterPostInitializationOutput(ctx => ctx.AddSource("ProximityTypeScriptCodeSyncAttribute.g.cs", @"
using System;

namespace SignalR.Proximity
{
    [AttributeUsage(AttributeTargets.Interface, Inherited = false, AllowMultiple = false)]
    public sealed class ProximityTypeScriptCodeSyncAttribute : Attribute
    {
        public string TargetPath { get; }

        public ProximityTypeScriptCodeSyncAttribute(string targetPath)
        {
            TargetPath = targetPath;
        }
    }
}"));

            // 1. Find interfaces with the attribute
            var pipelines = context.SyntaxProvider.ForAttributeWithMetadataName(
                AttributeName,
                predicate: (node, _) => node is InterfaceDeclarationSyntax,
                transform: (ctx, _) => GetContractInfo(ctx))
                .Where(x => x != null);

            // 2. Generate and Write
            context.RegisterSourceOutput(pipelines, (spc, source) =>
            {
                if (source == null) return;
                try
                {
                    GenerateAndWrite(spc, source, context);
                }
                catch (Exception ex)
                {
                    // Report diagnostic for error
                    var descriptor = new DiagnosticDescriptor(
                       "PRXGEN001",
                       "Error Generating TypeScript",
                       $"Error generating TS for {source.InterfaceName}: {ex.Message} {ex.StackTrace}",
                       "ProximityGenerator",
                       DiagnosticSeverity.Warning,
                       isEnabledByDefault: true);
                    spc.ReportDiagnostic(Diagnostic.Create(descriptor, Location.None));
                }
            });
        }

        private class ContractInfo
        {
            public ContractInfo(INamedTypeSymbol interfaceSymbol, string targetPath, string interfaceName, string ns, string? projectDirectory)
            {
                InterfaceSymbol = interfaceSymbol;
                TargetPath = targetPath;
                InterfaceName = interfaceName;
                Namespace = ns;
                ProjectDirectory = projectDirectory;
            }
            public INamedTypeSymbol InterfaceSymbol;
            public string TargetPath;
            public string InterfaceName;
            public string Namespace;
            public string? ProjectDirectory;
        }

        private ContractInfo? GetContractInfo(GeneratorAttributeSyntaxContext context)
        {
            var folder = GetProjectDirectory(context.SemanticModel.SyntaxTree);
            var att = context.Attributes.FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == AttributeName);
            if (att == null) return null;

            var targetPath = att.ConstructorArguments[0].Value?.ToString()!;

            return new ContractInfo(
                (INamedTypeSymbol)context.TargetSymbol,
                targetPath, context.TargetSymbol.Name,
                context.TargetSymbol.ContainingNamespace.ToDisplayString(),
                folder);
            ;
        }

        private string? GetProjectDirectory(SyntaxTree tree)
        {
            // Simple heuristic: get directory of the source file
            var path = tree.FilePath;
            if (string.IsNullOrEmpty(path)) return null;
            return Path.GetDirectoryName(path);
        }

        private void GenerateAndWrite(SourceProductionContext spc, ContractInfo info, IncrementalGeneratorInitializationContext globalCtx)
        {
            if (string.IsNullOrEmpty(info.ProjectDirectory)) return;

            var fullPath = Path.Combine(info.ProjectDirectory, info.TargetPath)!;
            var problems = new ContractProblems();
            problems.CheckMembers(info.InterfaceSymbol);
            var content = !problems.HasErrors ? TypeScriptWriter.Write(info.InterfaceSymbol, problems) : "";
            foreach (var problem in problems.All)
                spc.ReportDiagnostic(problem);
            if (problems.HasErrors) return;

            // Writing to disk (Side Effect!)
            // We check if content changed to avoid spamming IO
            if (File.Exists(fullPath))
            {
                var existing = File.ReadAllText(fullPath);
                if (existing == content) return;
            }

            // Determine directory
            var dir = Path.GetDirectoryName(fullPath)!;
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(fullPath, content);
        }
    }
}
