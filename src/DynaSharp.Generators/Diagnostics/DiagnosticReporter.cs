using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace DynaSharp.Generators;

/// <summary>
/// Turns diagnostic values back into diagnostics. This is the only code after the transform that touches the compilation, and it runs
/// only for types that have diagnostics.
/// </summary>
internal static class DiagnosticReporter
{
    public static void Report(SourceProductionContext output, EquatableArray<DiagnosticInfo> diagnostics, Compilation compilation)
    {
        Dictionary<string, SyntaxTree>? trees = null;
        foreach (var info in diagnostics)
        {
            // Only a location in a real tree reaches #pragma and .editorconfig. There is none for a base type in another project of an IDE
            // workspace, which is source without being in this compilation.
            Location location;
            if (info.Type is { } type)
            {
                location = EntityAttributeOf(compilation, type);
            }
            else
            {
                trees ??= TreesByPath(compilation);
                location = trees.TryGetValue(info.FilePath, out var tree) ? Location.Create(tree, info.Span) : Location.None;
            }

            var properties = info.Fix is { } fix ? ImmutableDictionary<string, string?>.Empty.Add(DiagnosticInfo.FixProperty, fix) : null;
            output.ReportDiagnostic(Diagnostic.Create(Descriptors.ById[info.Id], location, properties, [.. info.Arguments]));
        }
    }

    /// <summary>Where the <c>[DynamoDbEntity]</c> of a type of the compilation stands.</summary>
    /// <param name="compilation">The compilation.</param>
    /// <param name="metadataName">The metadata name of the type.</param>
    /// <returns>The place, or none when the compilation has no such type or the type no such attribute.</returns>
    internal static Location EntityAttributeOf(Compilation compilation, string metadataName) =>
        compilation.Assembly.GetTypeByMetadataName(metadataName) is { } type && AttributeReader.Find(type, WellKnownNames.EntityAttribute)?.ApplicationSyntaxReference is { } reference
            ? reference.GetSyntax().GetLocation()
            : Location.None;

    // The first tree of a path, as a search of the trees in order finds it.
    private static Dictionary<string, SyntaxTree> TreesByPath(Compilation compilation)
    {
        var trees = new Dictionary<string, SyntaxTree>(StringComparer.Ordinal);
        foreach (var tree in compilation.SyntaxTrees)
        {
            if (!trees.ContainsKey(tree.FilePath))
            {
                trees.Add(tree.FilePath, tree);
            }
        }

        return trees;
    }
}
