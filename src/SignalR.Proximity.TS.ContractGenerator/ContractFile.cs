using Microsoft.CodeAnalysis;
using System;
using System.Collections.Generic;

namespace SignalR.Proximity.TS.ContractGenerator
{
    /// <summary>
    /// The TypeScript file asked for by a contract. Compared by value, so that nothing is generated again without a change.
    /// </summary>
    internal sealed class ContractFile : IEquatable<ContractFile>
    {
        public ContractFile(string sourcePath, string targetPath, string content, IReadOnlyList<Diagnostic> problems)
        {
            SourcePath = sourcePath;
            TargetPath = targetPath;
            Content = content;
            Problems = problems;
        }

        /// <summary>The C# file that declares the contract.</summary>
        public string SourcePath { get; }

        /// <summary>The path written in the attribute, relative to the C# file.</summary>
        public string TargetPath { get; }

        public string Content { get; }

        public IReadOnlyList<Diagnostic> Problems { get; }

        public bool Equals(ContractFile? other) =>
            other != null && SourcePath == other.SourcePath && TargetPath == other.TargetPath && Content == other.Content
            && Problems.Count == 0 && other.Problems.Count == 0;

        public override bool Equals(object? obj) => Equals(obj as ContractFile);

        public override int GetHashCode() => (SourcePath, TargetPath, Content).GetHashCode();
    }
}
