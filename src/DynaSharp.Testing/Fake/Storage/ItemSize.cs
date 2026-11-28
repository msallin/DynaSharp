using System.Text;

namespace DynaSharp.Testing.Fake;

/// <summary>
/// The size of an item as DynamoDB counts it, the one measure behind the limit of 400 KB, the page of 1 MB, the capacity units and <c>TableSizeBytes</c>.
/// </summary>
/// <remarks>
/// The rules of the Developer Guide, "Item sizes and formats": an attribute is the UTF-8 bytes of its name plus its value. A string is its UTF-8 bytes, a binary its bytes, a number
/// 1 byte per two significant digits, rounded up, plus 1, a boolean or a null 1 byte. A list or a map is 3 bytes plus 1 byte per element plus the elements, with the name of each
/// entry of a map. A set is the sum of its elements. <c>{"name":{"S":"Alice"}}</c> is 4 + 5 = 9 bytes, <c>{"n":{"N":"123"}}</c> 1 + 2 + 1 = 4.
/// </remarks>
internal static class ItemSize
{
    /// <summary>The largest item DynamoDB stores.</summary>
    public const int MaxItemBytes = 400 * 1024;

    /// <summary>Measures an item.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The size in bytes.</returns>
    public static long Of(Item item)
    {
        long size = 0;
        foreach (var (name, value) in item)
        {
            size += Encoding.UTF8.GetByteCount(name) + Of(value);
        }

        return size;
    }

    /// <summary>Measures a value without a name, such as the value of a key.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The size in bytes.</returns>
    public static long Of(AttributeValue value)
    {
        switch (value.Type)
        {
            case AttributeType.String:
                return Encoding.UTF8.GetByteCount(value.AsString());
            case AttributeType.Number:
                return OfNumber(value.AsNumber());
            case AttributeType.Binary:
                return value.AsBinary().Length;
            case AttributeType.List:
                var list = value.AsList();
                long listSize = 3;
                for (var i = 0; i < list.Count; i++)
                {
                    listSize += 1 + Of(list[i]);
                }

                return listSize;
            case AttributeType.Map:
                return 3 + OfEntries((Item)value.AsMap());
            case AttributeType.StringSet:
                return SumOf(value.AsStringSet(), static element => Encoding.UTF8.GetByteCount(element));
            case AttributeType.NumberSet:
                return SumOf(value.AsNumberSet(), OfNumber);
            case AttributeType.BinarySet:
                return SumOf(value.AsBinarySet(), static element => element.Length);
            default:
                return 1;
        }
    }

    private static long OfEntries(Item map)
    {
        long size = 0;
        foreach (var (name, element) in map)
        {
            size += 1 + Encoding.UTF8.GetByteCount(name) + Of(element);
        }

        return size;
    }

    private static long SumOf<T>(IReadOnlyList<T> elements, Func<T, long> measure)
    {
        long size = 0;
        for (var i = 0; i < elements.Count; i++)
        {
            size += measure(elements[i]);
        }

        return size;
    }

    private static long OfNumber(string text) => ((DecimalNumber.SignificantDigitsOf(text) + 1) / 2) + 1;
}
