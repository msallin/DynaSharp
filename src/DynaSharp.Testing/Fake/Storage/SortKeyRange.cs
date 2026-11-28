namespace DynaSharp.Testing.Fake;

/// <summary>A condition on the sort key of a key condition. The values have the type of the sort key; the parser of key conditions checks that.</summary>
/// <param name="Operator">The comparison.</param>
/// <param name="Value">The value, the lower end of <see cref="SortKeyOperator.Between"/>, or the prefix of <see cref="SortKeyOperator.BeginsWith"/>.</param>
/// <param name="Upper">The upper end of <see cref="SortKeyOperator.Between"/>, else <see langword="null"/>.</param>
internal sealed record SortKeyRange(SortKeyOperator Operator, AttributeValue Value, AttributeValue? Upper = null)
{
    /// <summary>Tells whether a sort key value satisfies the condition.</summary>
    /// <param name="sortKey">The value, of the type of the sort key.</param>
    /// <returns><see langword="true"/> if it does.</returns>
    public bool Admits(AttributeValue sortKey) => Position(sortKey) == 0;

    /// <summary>
    /// Tells where a sort key value is in the order of sort keys, relative to the values the condition admits, which are one run in that order for every operator, <c>begins_with</c>
    /// included: the values with a prefix follow the prefix itself.
    /// </summary>
    /// <param name="sortKey">The value, of the type of the sort key.</param>
    /// <returns>-1 below what the condition admits, 0 admitted, 1 above it.</returns>
    public int Position(AttributeValue sortKey)
    {
        var order = AttributeComparer.Instance.Compare(sortKey, Value);
        return Operator switch
        {
            SortKeyOperator.Equal => Math.Sign(order),
            SortKeyOperator.LessThan => order < 0 ? 0 : 1,
            SortKeyOperator.LessThanOrEqual => order <= 0 ? 0 : 1,
            SortKeyOperator.GreaterThan => order > 0 ? 0 : -1,
            SortKeyOperator.GreaterThanOrEqual => order >= 0 ? 0 : -1,
            SortKeyOperator.Between => order < 0 ? -1 : AttributeComparer.Instance.Compare(sortKey, Upper!.Value) > 0 ? 1 : 0,
            _ => BeginsWith(sortKey, Value) ? 0 : Math.Sign(order),
        };
    }

    // A prefix of characters is a prefix of UTF-8 bytes and the other way round, because UTF-8 never splits a character's bytes over two characters.
    private static bool BeginsWith(AttributeValue sortKey, AttributeValue prefix) => sortKey.Type == AttributeType.String
        ? sortKey.AsString().StartsWith(prefix.AsString(), StringComparison.Ordinal)
        : sortKey.AsBinary().Span.StartsWith(prefix.AsBinary().Span);
}
