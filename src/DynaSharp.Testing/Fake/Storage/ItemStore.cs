namespace DynaSharp.Testing.Fake;

/// <summary>
/// The items of a table or of an index, by partition and then by slot, both in the order of <see cref="AttributeComparer"/>, each with its size. Not thread-safe: the fake holds its
/// gate around every use.
/// </summary>
internal sealed class ItemStore
{
    private readonly SortedDictionary<AttributeValue, SortedList<SlotKey, StoredItem>> _partitions = new(AttributeComparer.Instance);

    /// <summary>Gets the number of items.</summary>
    public int Count { get; private set; }

    /// <summary>Gets the size of the items, the sum of the sizes they were stored with.</summary>
    public long SizeBytes { get; private set; }

    /// <summary>Gets an item.</summary>
    /// <param name="partition">The partition key.</param>
    /// <param name="slot">The slot.</param>
    /// <returns>The stored item, or <see langword="null"/>.</returns>
    public Item? Get(AttributeValue partition, SlotKey slot) =>
        _partitions.TryGetValue(partition, out var items) && items.TryGetValue(slot, out var stored) ? stored.Item : null;

    /// <summary>Puts an item, or replaces the one in its slot.</summary>
    /// <param name="partition">The partition key.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="item">The item, which the store keeps as it is.</param>
    /// <param name="size">Its size by <see cref="ItemSize"/>.</param>
    /// <returns>The item it replaced, or <see langword="null"/>.</returns>
    public Item? Set(AttributeValue partition, SlotKey slot, Item item, long size)
    {
        if (!_partitions.TryGetValue(partition, out var items))
        {
            items = new SortedList<SlotKey, StoredItem>(SlotComparer.Instance);
            _partitions.Add(partition, items);
        }

        var at = items.IndexOfKey(slot);
        if (at < 0)
        {
            items.Add(slot, new StoredItem(item, size));
            Count++;
            SizeBytes += size;
            return null;
        }

        var old = items.Values[at];
        items.SetValueAtIndex(at, new StoredItem(item, size));
        SizeBytes += size - old.Size;
        return old.Item;
    }

    /// <summary>Removes the item of a slot. A partition without items goes away with its last item.</summary>
    /// <param name="partition">The partition key.</param>
    /// <param name="slot">The slot.</param>
    /// <returns>The item it removed, or <see langword="null"/>.</returns>
    public Item? Remove(AttributeValue partition, SlotKey slot)
    {
        if (!_partitions.TryGetValue(partition, out var items))
        {
            return null;
        }

        var at = items.IndexOfKey(slot);
        if (at < 0)
        {
            return null;
        }

        var old = items.Values[at];
        items.RemoveAt(at);
        Count--;
        SizeBytes -= old.Size;
        if (items.Count == 0)
        {
            _partitions.Remove(partition);
        }

        return old.Item;
    }

    /// <summary>Enumerates the items of one partition in the order of their slots, or the other way round, after a slot and within a condition on the sort key.</summary>
    /// <param name="partition">The partition key.</param>
    /// <param name="range">The condition on the sort key of the slots, or <see langword="null"/> for all.</param>
    /// <param name="forward"><see langword="false"/> to start at the last slot.</param>
    /// <param name="after">The slot to go on after, in the direction of the read, or <see langword="null"/> to start at the first.</param>
    /// <returns>The items. The store must not change while it is enumerated.</returns>
    public IEnumerable<StoredItem> Partition(AttributeValue partition, SortKeyRange? range, bool forward, SlotKey? after)
    {
        if (!_partitions.TryGetValue(partition, out var items))
        {
            return [];
        }

        // What a condition on the sort key admits is one run of slots, so the read seeks to its ends instead of testing every slot.
        var keys = items.Keys;
        var first = range is null ? 0 : FirstAtOrPast(keys, range, 0);
        var end = range is null ? keys.Count : FirstAtOrPast(keys, range, 1);
        if (after is { } start)
        {
            if (forward)
            {
                first = Math.Max(first, FirstAfter(keys, start, orAt: false));
            }
            else
            {
                end = Math.Min(end, FirstAfter(keys, start, orAt: true));
            }
        }

        return Run(items.Values, first, end, forward);
    }

    /// <summary>Enumerates every partition in order, each with its items in the order of their slots.</summary>
    /// <returns>The partitions. The store must not change while it is enumerated.</returns>
    public IEnumerable<KeyValuePair<AttributeValue, SortedList<SlotKey, StoredItem>>> Partitions() => _partitions;

    private static IEnumerable<StoredItem> Run(IList<StoredItem> items, int first, int end, bool forward)
    {
        if (forward)
        {
            for (var i = first; i < end; i++)
            {
                yield return items[i];
            }
        }
        else
        {
            for (var i = end - 1; i >= first; i--)
            {
                yield return items[i];
            }
        }
    }

    // The first slot whose sort key the range puts at or past a position: 0 finds the first it admits, 1 the first above it.
    private static int FirstAtOrPast(IList<SlotKey> keys, SortKeyRange range, int position)
    {
        var low = 0;
        var high = keys.Count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (range.Position(keys[middle].Sort) >= position)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        return low;
    }

    // The first slot after a slot, or at or after it.
    private static int FirstAfter(IList<SlotKey> keys, SlotKey slot, bool orAt)
    {
        var low = 0;
        var high = keys.Count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            var order = SlotComparer.Instance.Compare(keys[middle], slot);
            if (order > 0 || (orAt && order == 0))
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        return low;
    }

    /// <summary>Orders slots by their three values in turn.</summary>
    internal sealed class SlotComparer : IComparer<SlotKey>
    {
        public static readonly SlotComparer Instance = new();

        private SlotComparer()
        {
        }

        public int Compare(SlotKey x, SlotKey y)
        {
            var order = AttributeComparer.Instance.Compare(x.Sort, y.Sort);
            if (order == 0)
            {
                order = AttributeComparer.Instance.Compare(x.TablePartition, y.TablePartition);
            }

            return order != 0 ? order : AttributeComparer.Instance.Compare(x.TableSort, y.TableSort);
        }
    }
}
