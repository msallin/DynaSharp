using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using DynaSharp.Mapping;
using DynaSharp.Operations;
using DynaSharp.Serialization;

namespace DynaSharp.Fluent;

/// <summary>
/// The gets of a batch that hand out a slot. DynamoDB answers a batch per table and in no order, with nothing that says which key an item answers, so an item is matched to its
/// get by the values of its key: a string by its text, a number by its value, so that <c>1.50</c> is <c>1.5</c>, and a binary value by its bytes.
/// </summary>
/// <remarks>
/// An item that answers a slot is kept as a copy of its JSON and read when the slot is read, so a type that does not fit fails there, as in a transaction. What a response
/// matched waits until the whole response is read, so a response that fails halfway leaves the slots as they were, as it leaves the items.
/// </remarks>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The buffer holds the form of one number at a time, a small array that goes with the slots of the batch.")]
internal sealed class BatchSlots
{
    private readonly List<Entry> _entries = [];
    private readonly Dictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> _byKey = new Dictionary<string, int>(StringComparer.Ordinal).GetAlternateLookup<ReadOnlySpan<char>>();
    private readonly PooledByteBuffer _number = new(ArrayPool<byte>.Shared, firstRentLength: 64);
    private readonly List<(int Slot, Range Json)> _pending = [];
    private char[] _key = new char[64];

    /// <summary>Reads the item of a slot.</summary>
    /// <typeparam name="T">How the item is read.</typeparam>
    /// <param name="slots">The slots of the batch, or <see langword="null"/> if it handed out none.</param>
    /// <param name="slot">The slot.</param>
    /// <returns>The item, or not found if DynamoDB has none under the key.</returns>
    /// <exception cref="ArgumentException">The slot is a default value, or it comes from another batch.</exception>
    /// <exception cref="InvalidOperationException">The batch gave up before DynamoDB answered the key of the slot.</exception>
    /// <exception cref="DynamoDbMappingException">The item cannot be read as <typeparamref name="T"/>.</exception>
    public static GetResult<T> Read<T>(BatchSlots? slots, BatchSlot<T> slot)
        where T : IDynamoDbDocument<T>
    {
        var index = slot.Index;
        if (slots is null || index >= slots._entries.Count)
        {
            throw new ArgumentException("This slot comes from another batch: this one handed out fewer slots.", nameof(slot));
        }

        var entry = slots._entries[index];
        if (entry.Alias >= 0)
        {
            entry = slots._entries[entry.Alias];
        }

        if (entry.Unprocessed)
        {
            throw new InvalidOperationException("The batch gave up before DynamoDB answered the key of this slot, so the key is among UnprocessedKeys.");
        }

        if (entry.Item is null)
        {
            return new GetResult<T>(default, false, null);
        }

        var reader = new DynamoDbReader(entry.Item);
        reader.ReadStartItem();
        return new GetResult<T>(T.ReadAttributes(ref reader), true, null);
    }

    /// <summary>Adds a get.</summary>
    /// <param name="table">The table of the get.</param>
    /// <param name="keyJson">The key as the request has it: <c>{"pk":{"S":"a"}}</c>.</param>
    /// <param name="action">The index of the get among the actions of the batch.</param>
    /// <returns>The index of the slot.</returns>
    public int Add(TableModel table, ReadOnlySpan<byte> keyJson, int action)
    {
        var reader = new DynamoDbReader(keyJson);
        reader.ReadStartItem();
        var index = _entries.Count;

        // The same key twice reads one item, which the second slot finds through the first.
        var key = KeyOf(reader, table);
        var alias = _byKey.TryAdd(key, index) ? -1 : _byKey[key];
        _entries.Add(new Entry(table, action, alias));
        return index;
    }

    /// <summary>Finds the table of a slot by its name.</summary>
    /// <param name="tableName">The name of the table.</param>
    /// <returns>The table, or <see langword="null"/> if no get with a slot reads it.</returns>
    public TableModel? TableNamed(string tableName)
    {
        foreach (var entry in _entries)
        {
            if (entry.Table.Name == tableName)
            {
                return entry.Table;
            }
        }

        return null;
    }

    /// <summary>Matches an item of a response to its slot, which takes it once the response is read through, see <see cref="Commit"/>.</summary>
    /// <param name="table">The table the item comes from.</param>
    /// <param name="item">A copy of the reader, positioned on the opening brace of the item.</param>
    /// <param name="json">Where the item stands in the response.</param>
    /// <returns><see langword="true"/> if a slot asked for the item.</returns>
    public bool TryMatch(TableModel table, DynamoDbReader item, Range json)
    {
        if (!_byKey.TryGetValue(KeyOf(item, table), out var slot))
        {
            return false;
        }

        _pending.Add((slot, json));
        return true;
    }

    /// <summary>Keeps what a response that was read through matched.</summary>
    /// <param name="response">The response.</param>
    public void Commit(ReadOnlySpan<byte> response)
    {
        foreach (var (slot, json) in _pending)
        {
            _entries[slot] = _entries[slot] with { Item = response[json].ToArray() };
        }

        _pending.Clear();
    }

    /// <summary>Forgets what a response that could not be read matched.</summary>
    public void Discard() => _pending.Clear();

    /// <summary>Marks the gets that a batch that gave up has no answer for: those from <paramref name="unsentFrom"/> on, and those in what DynamoDB left.</summary>
    /// <param name="unsentFrom">The first action that was never accepted.</param>
    /// <param name="carry">What the last response left, in the form of <c>RequestItems</c>, or empty.</param>
    public void MarkUnprocessed(int unsentFrom, ReadOnlySpan<byte> carry)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].Action >= unsentFrom)
            {
                _entries[i] = _entries[i] with { Unprocessed = true };
            }
        }

        if (carry.IsEmpty)
        {
            return;
        }

        // {"Shop":{"Keys":[{...}],"ConsistentRead":true},"Other":{...}}
        var reader = new DynamoDbReader(carry);
        reader.ReadStartItem();
        while (reader.TryReadAttributeName())
        {
            var table = TableNamed(reader.GetAttributeName());
            reader.ReadStartItem();
            while (reader.TryReadAttributeName())
            {
                if (table is not null && reader.AttributeNameEquals("Keys"u8))
                {
                    MarkKeys(ref reader, table);
                }
                else
                {
                    OperationJson.SkipValue(ref reader);
                }
            }
        }
    }

    // The table and the values of its key attributes, in one form for the request and the response: the name of the table, a zero, the length of the partition key value
    // in two characters, and a type and a canonical value each for the partition and the sort key, in that order whatever the order of the JSON. It is written to one buffer,
    // which holds it until the next key.
    private ReadOnlySpan<char> KeyOf(DynamoDbReader item, TableModel table)
    {
        var length = 0;
        Append(ref length, table.Name);
        Append(ref length, "\0\0\0"); // The zero, and room for the length.
        var values = length;
        var partition = -1;
        var partitionEnd = values;
        while (item.TryReadAttributeName())
        {
            if (item.Json.ValueTextEquals(table.PartitionKeyName))
            {
                partition = length;
                AppendValue(ref item, ref length);
                partitionEnd = length;
            }
            else if (item.Json.ValueTextEquals(table.SortKeyName.AsSpan()))
            {
                AppendValue(ref item, ref length);
            }
            else
            {
                item.SkipAttributeValue();
            }
        }

        // A sort key that came first goes behind the partition key: reversing both and then each turns [sort][partition] into [partition][sort].
        var both = _key.AsSpan(values, length - values);
        if (partition > values)
        {
            var sortLength = partition - values;
            both.Reverse();
            both[..^sortLength].Reverse();
            both[^sortLength..].Reverse();
        }

        var partitionLength = partition < 0 ? 0 : partitionEnd - partition;
        _key[values - 2] = (char)(partitionLength >> 16);
        _key[values - 1] = (char)partitionLength;
        return _key.AsSpan(0, length);
    }

    private void AppendValue(ref DynamoDbReader item, ref int length)
    {
        var type = item.ReadStartAttribute();
        var text = item.Json.ValueSpan;
        switch (type)
        {
            case AttributeType.Number:
                Append(ref length, "N");

                // A text that is no number stays as it came; DynamoDB rejects it in a key anyway.
                _number.Truncate(0);
                if (NumberOrder.TryAppend(text, _number))
                {
                    Convert.TryToHexString(_number.WrittenSpan, Room(length, _number.WrittenCount * 2), out var hex);
                    length += hex;
                }
                else
                {
                    length += Encoding.UTF8.GetChars(text, Room(length, text.Length));
                }

                break;
            case AttributeType.Binary:
                Append(ref length, "B");
                var bytes = item.GetBinary();
                Convert.TryToBase64Chars(bytes, Room(length, ((bytes.Length + 2) / 3) * 4), out var base64);
                length += base64;
                break;
            default:
                Append(ref length, "S");
                length += item.Json.CopyString(Room(length, text.Length));
                break;
        }

        item.ReadEndAttribute();
    }

    private void Append(ref int length, ReadOnlySpan<char> text)
    {
        text.CopyTo(Room(length, text.Length));
        length += text.Length;
    }

    // Room for that many characters behind the first ones; unescaping never makes a text longer than its bytes.
    private Span<char> Room(int length, int needed)
    {
        if (_key.Length < length + needed)
        {
            Array.Resize(ref _key, Math.Max(_key.Length * 2, length + needed));
        }

        return _key.AsSpan(length, needed);
    }

    private void MarkKeys(ref DynamoDbReader reader, TableModel table)
    {
        OperationJson.ReadStartArray(ref reader);
        while (reader.TryReadStartItem())
        {
            // A key of the table of the command without a slot is in the carry too.
            if (_byKey.TryGetValue(KeyOf(reader, table), out var slot))
            {
                _entries[slot] = _entries[slot] with { Unprocessed = true };
            }

            reader.Json.Skip();
        }
    }

    private readonly record struct Entry(TableModel Table, int Action, int Alias)
    {
        public byte[]? Item { get; init; }

        public bool Unprocessed { get; init; }
    }
}
