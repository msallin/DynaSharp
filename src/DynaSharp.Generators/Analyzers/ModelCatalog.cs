using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;

namespace DynaSharp.Generators;

/// <summary>
/// The models of the mapped types one compilation uses, each built once for all analyzers, so that an analyzer knows what the generator knows, also of a type from metadata.
/// The analyzers ask it at once from many threads.
/// </summary>
internal sealed class ModelCatalog
{
    private static readonly ConditionalWeakTable<Compilation, ModelCatalog> Catalogs = new();

    private readonly Compilation _compilation;

    private readonly ConcurrentDictionary<INamedTypeSymbol, TypeModel?> _models = new(SymbolEqualityComparer.Default);

    private ModelCatalog(Compilation compilation)
    {
        _compilation = compilation;
    }

    /// <summary>The catalog of a compilation, which every analyzer of it shares.</summary>
    /// <param name="compilation">The compilation.</param>
    /// <returns>The catalog.</returns>
    public static ModelCatalog For(Compilation compilation) => Catalogs.GetValue(compilation, static key => new ModelCatalog(key));

    /// <summary>The model of a type.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The model. Item, a type without an attribute and a type with errors have none, so nothing can be said about them.</returns>
    public TypeModel? ModelOf(INamedTypeSymbol type) => _models.GetOrAdd(type, Read);

    private TypeModel? Read(INamedTypeSymbol type)
    {
        MappedKind kind;
        if (AttributeReader.Find(type, WellKnownNames.EntityAttribute) is not null)
        {
            kind = MappedKind.Entity;
        }
        else if (AttributeReader.Find(type, WellKnownNames.DocumentAttribute) is not null)
        {
            kind = MappedKind.Document;
        }
        else
        {
            return null;
        }

        return ModelBuilder.ModelOf(type, kind, _compilation);
    }
}
