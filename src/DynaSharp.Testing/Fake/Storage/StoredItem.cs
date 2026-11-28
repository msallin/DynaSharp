namespace DynaSharp.Testing.Fake;

/// <summary>An item as a store holds it, with its size by <see cref="ItemSize"/>, measured once when it was stored.</summary>
/// <param name="Item">The item, which the caller must not change.</param>
/// <param name="Size">Its size in bytes.</param>
internal readonly record struct StoredItem(Item Item, long Size);
