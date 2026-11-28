namespace DynaSharp.Testing.Fake;

/// <summary>An item that <see cref="FakeTable.Check"/> found fit for its table, as the table stores it, so that a write checked first does not check again.</summary>
/// <param name="Stored">The item in its stored form, a copy.</param>
/// <param name="Key">Its key.</param>
/// <param name="Size">Its size by <see cref="ItemSize"/>.</param>
internal readonly record struct CheckedItem(Item Stored, ItemKey Key, long Size);
