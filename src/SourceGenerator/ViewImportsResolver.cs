using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace RazorSlices.SourceGenerator;

/// <summary>
/// Resolves the effective @inherits and @using directives for a Razor slice
/// by traversing the _ViewImports.cshtml hierarchy.
/// </summary>
internal static class ViewImportsResolver
{
    private const string ViewImportsFileName = "_ViewImports.cshtml";

    /// <summary>
    /// Builds a dictionary mapping logical project-relative directories to their parsed _ViewImports directives.
    /// </summary>
    internal static Dictionary<string, ViewImportsDirectives> BuildViewImportsMap(
        ImmutableArray<RazorSourceFile> allFiles,
        string projectDirectory)
    {
        var map = new Dictionary<string, ViewImportsDirectives>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in allFiles)
        {
            var relativeFilePath = RazorSliceProxyGenerator.GetLogicalRelativePath(file, projectDirectory);
            RazorSliceProxyGenerator.SplitLogicalPath(relativeFilePath, out var logicalDirectory, out var logicalFileName);
            if (!string.Equals(logicalFileName, ViewImportsFileName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var sourceText = file.Text.GetText();
            if (sourceText is null)
            {
                continue;
            }

            var inheritsDirective = RazorDirectiveParser.ParseInheritsDirective(sourceText);
            var usingDirectives = RazorDirectiveParser.ParseUsingDirectives(sourceText);
            var namespaceDirective = RazorDirectiveParser.ParseNamespaceDirective(sourceText);

            map[logicalDirectory] = new ViewImportsDirectives(file.Text.Path, inheritsDirective, usingDirectives, namespaceDirective,
                RazorDirectiveParser.ParseDirectiveValues(sourceText, "implements"),
                RazorDirectiveParser.ParseDirectiveValues(sourceText, "inject"));
        }

        return map;
    }

    /// <summary>
    /// Resolves the effective directives for a slice file by walking the logical directory hierarchy
    /// from project root down to the slice's directory and merging _ViewImports.cshtml directives.
    /// </summary>
    /// <param name="sliceLogicalDirectory">Normalized project-relative directory of the slice (empty string for project root).</param>
    /// <param name="sliceFilePath">Physical path to the slice or helper .cshtml file.</param>
    /// <param name="viewImportsMap">Pre-built map of logical directory → parsed _ViewImports directives.</param>
    /// <param name="sliceSourceText">The source text of the slice file itself.</param>
    /// <returns>The resolved directives including the effective @inherits and accumulated @using directives.</returns>
    internal static ResolvedDirectives ResolveDirectives(
        string sliceLogicalDirectory,
        string sliceFilePath,
        Dictionary<string, ViewImportsDirectives> viewImportsMap,
        SourceText sliceSourceText)
    {
        // Parse the slice file's own directives
        var sliceInherits = RazorDirectiveParser.ParseInheritsDirective(sliceSourceText);
        var sliceUsings = RazorDirectiveParser.ParseUsingDirectives(sliceSourceText);
        var sliceNamespace = RazorDirectiveParser.ParseNamespaceDirective(sliceSourceText);
        var interfaces = new List<string>();
        var injections = new List<string>();

        // Collect all _ViewImports directories from project root down to slice directory
        var directoryChain = GetDirectoryChain(sliceLogicalDirectory);

        // Accumulate usings from outermost to innermost (parent first, child last)
        var accumulatedUsings = new List<UsingDirective>();
        string? effectiveInherits = null;
        string? effectiveNamespace = null;
        string? effectiveNamespaceFilePath = null;

        foreach (var dir in directoryChain)
        {
            if (viewImportsMap.TryGetValue(dir, out var directives))
            {
                // @using accumulates
                accumulatedUsings.AddRange(directives.UsingDirectives);
                interfaces.AddRange(directives.Interfaces);
                injections.AddRange(directives.Injections);
                // @inherits: innermost (child) wins, so keep overwriting
                if (directives.InheritsDirective is not null)
                {
                    effectiveInherits = directives.InheritsDirective;
                }

                if (directives.NamespaceDirective is not null)
                {
                    effectiveNamespace = directives.NamespaceDirective;
                    effectiveNamespaceFilePath = directives.FilePath;
                }
            }
        }

        // Slice's own usings come last (most specific)
        accumulatedUsings.AddRange(sliceUsings);

        // Slice's own @inherits wins over any _ViewImports @inherits
        if (sliceInherits is not null)
        {
            effectiveInherits = sliceInherits;
        }

        if (sliceNamespace is not null)
        {
            effectiveNamespace = sliceNamespace;
        }
        else if (effectiveNamespace is not null && effectiveNamespaceFilePath is not null)
        {
            effectiveNamespace = AppendNamespaceSuffix(effectiveNamespace, effectiveNamespaceFilePath, sliceFilePath);
        }

        interfaces.AddRange(RazorDirectiveParser.ParseDirectiveValues(sliceSourceText, "implements"));
        injections.AddRange(RazorDirectiveParser.ParseDirectiveValues(sliceSourceText, "inject"));
        return new ResolvedDirectives(effectiveInherits, accumulatedUsings, effectiveNamespace, interfaces, injections);
    }

    /// <summary>
    /// Returns the logical directory chain from project root down to <paramref name="logicalDirectory"/> (inclusive),
    /// ordered from outermost to innermost.
    /// </summary>
    private static List<string> GetDirectoryChain(string logicalDirectory)
    {
        var chain = new List<string>();
        if (string.IsNullOrEmpty(logicalDirectory) || logicalDirectory == ".")
        {
            chain.Add("");
            return chain;
        }

        var normalized = logicalDirectory.Replace('\\', '/').TrimEnd('/');
        var isOutsideProject = Path.IsPathRooted(normalized)
            || normalized == ".."
            || normalized.StartsWith("../", StringComparison.Ordinal)
            || (normalized.Length >= 2 && normalized[1] == ':' && char.IsLetter(normalized[0]));

        if (!isOutsideProject)
        {
            chain.Add("");
            var start = 0;
            while (start < normalized.Length)
            {
                var slash = normalized.IndexOf('/', start);
                if (slash < 0)
                {
                    chain.Add(normalized);
                    break;
                }

                if (slash > 0)
                {
                    chain.Add(normalized.Substring(0, slash));
                }

                start = slash + 1;
            }

            return chain;
        }

        // Fallback for out-of-project physical paths without TargetPath metadata
        var current = normalized;
        while (!string.IsNullOrEmpty(current))
        {
            chain.Add(current);
            var lastSlash = current.LastIndexOf('/');
            if (lastSlash <= 0)
            {
                break;
            }

            current = current.Substring(0, lastSlash);
        }

        chain.Reverse();
        return chain;
    }

    private static string AppendNamespaceSuffix(string baseNamespace, string importFilePath, string sliceFilePath)
    {
        // Microsoft.NET.Sdk.Razor computes inherited @namespace suffixes from the physical directory
        // relationship between the _ViewImports.cshtml file and the target .cshtml file.
        var importDirectory = GetNormalizedDirectoryPrefix(importFilePath);
        var sliceDirectory = GetNormalizedDirectoryPrefix(sliceFilePath);
        if (importDirectory is null ||
            sliceDirectory is null ||
            sliceDirectory.Length == 0 ||
            string.Equals(sliceDirectory, importDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return baseNamespace;
        }

        string relativeSubDirectory;
        if (importDirectory.Length == 0)
        {
            if (sliceDirectory[0] == '/' ||
                (sliceDirectory.Length >= 2 && sliceDirectory[1] == ':' && char.IsLetter(sliceDirectory[0])))
            {
                return baseNamespace;
            }

            relativeSubDirectory = sliceDirectory;
        }
        else if (sliceDirectory.StartsWith(importDirectory, StringComparison.OrdinalIgnoreCase))
        {
            relativeSubDirectory = sliceDirectory.Substring(importDirectory.Length);
        }
        else
        {
            return baseNamespace;
        }

        var segments = relativeSubDirectory.Split('/');
        var sanitized = new List<string>(segments.Length);
        foreach (var segment in segments)
        {
            if (segment.Length == 0)
            {
                continue;
            }

            sanitized.Add(CSharpHelpers.IsValidTypeName(segment)
                ? segment
                : CSharpHelpers.CreateValidTypeName(segment));
        }

        return sanitized.Count == 0
            ? baseNamespace
            : $"{baseNamespace}.{string.Join(".", sanitized)}";
    }

    private static string? GetNormalizedDirectoryPrefix(string? filePath)
    {
        if (filePath is null || filePath.Length == 0)
        {
            return null;
        }

        var normalized = filePath.Replace('\\', '/');
        while (normalized.Contains("//"))
        {
            normalized = normalized.Replace("//", "/");
        }

        var lastSlash = normalized.LastIndexOf('/');
        return lastSlash < 0 ? "" : normalized.Substring(0, lastSlash + 1);
    }
}

internal readonly struct ViewImportsDirectives(string filePath, string? inheritsDirective, List<UsingDirective> usingDirectives, string? namespaceDirective,
    List<string> interfaces, List<string> injections)
{
    public string FilePath { get; } = filePath;
    public string? InheritsDirective { get; } = inheritsDirective;
    public List<UsingDirective> UsingDirectives { get; } = usingDirectives;

    public string? NamespaceDirective { get; } = namespaceDirective;
    public List<string> Interfaces { get; } = interfaces;
    public List<string> Injections { get; } = injections;
}

internal readonly struct ResolvedDirectives(string? inheritsDirective, List<UsingDirective> usingDirectives, string? namespaceDirective,
    List<string> interfaces, List<string> injections)
{

    /// <summary>
    /// The effective @inherits directive value (from the slice or nearest _ViewImports).
    /// </summary>
    public string? InheritsDirective { get; } = inheritsDirective;

    /// <summary>
    /// All accumulated @using directives from the _ViewImports hierarchy and the slice itself.
    /// </summary>
    public List<UsingDirective> UsingDirectives { get; } = usingDirectives;

    /// <summary>
    /// The effective @namespace directive value (from the slice or nearest _ViewImports).
    /// </summary>
    public string? NamespaceDirective { get; } = namespaceDirective;
    public List<string> Interfaces { get; } = interfaces;
    public List<string> Injections { get; } = injections;
}
