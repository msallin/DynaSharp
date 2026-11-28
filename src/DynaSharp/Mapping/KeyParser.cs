using System.ComponentModel;
using DynaSharp.Serialization;

namespace DynaSharp.Mapping;

/// <summary>Reads the values of the inputs of a key of the table from the key of a request, for an update that writes an index key made of them or stores them.</summary>
/// <param name="key">A reader of the key, positioned after its opening brace. The parser finds its own attribute.</param>
/// <param name="values">What holds the values it reads.</param>
/// <param name="parsed">Where the values go, in the order of the inputs. A position stays <see langword="null"/> for an input the text does not give back.</param>
/// <returns><see langword="true"/> if the key has the attribute and it fits the template; <see langword="false"/> otherwise.</returns>
/// <remarks>Infrastructure: compatible only within a package version, because generated code comes from the generator of the same package.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public delegate bool KeyParser(DynamoDbReader key, KeyInputValues values, Span<KeyInputValue?> parsed);
