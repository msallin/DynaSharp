using System.ComponentModel;
using DynaSharp.Serialization;

namespace DynaSharp.Mapping;

/// <summary>Writes an attribute value made of key input values: a key of an index from its inputs, or the attribute of one input.</summary>
/// <param name="writer">The writer, positioned where the attribute value goes.</param>
/// <param name="values">The values, in the order of the inputs, none of them <see langword="null"/>.</param>
/// <remarks>Infrastructure: compatible only within a package version, because generated code comes from the generator of the same package.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public delegate void KeyValueWriter(DynamoDbWriter writer, ReadOnlySpan<KeyInputValue> values);
