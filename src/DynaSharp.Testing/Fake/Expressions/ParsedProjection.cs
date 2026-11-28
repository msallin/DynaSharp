namespace DynaSharp.Testing.Fake;

/// <summary>A parsed <c>ProjectionExpression</c>.</summary>
/// <param name="paths">The paths it names, none inside another.</param>
internal sealed class ParsedProjection(IReadOnlyList<DocumentPath> paths)
{
    private readonly Projection _projection = new(paths);

    /// <summary>Gets the paths it names, in the order of the expression.</summary>
    public IReadOnlyList<DocumentPath> Paths { get; } = paths;

    /// <summary>Gives what the projection takes of an item: the paths it names, nested ones included, and nothing else, not even the key.</summary>
    /// <param name="item">The item.</param>
    /// <returns>A new item.</returns>
    public Item Apply(Item item) => _projection.Apply(item);
}
