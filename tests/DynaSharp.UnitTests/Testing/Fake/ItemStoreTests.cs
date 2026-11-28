using DynaSharp.Testing.Fake;

namespace DynaSharp.UnitTests.Testing.Fake;

public sealed class ItemStoreTests
{
    private static readonly SlotKey One = new(AttributeValue.FromNumber("1"), AttributeValue.Null, AttributeValue.Null);
    private static readonly SlotKey Two = new(AttributeValue.FromNumber("2"), AttributeValue.Null, AttributeValue.Null);

    [Test]
    public async Task Set_SameSlotTwice_ReplacesAndCountsOnce()
    {
        // Arrange
        var store = new ItemStore();
        store.Set("p", One, new Item { ["v"] = 1 }, 0);

        // Act
        store.Set("p", One, new Item { ["v"] = 2 }, 0);

        // Assert
        await Assert.That((store.Count, store.Get("p", One)!["v"].AsNumber())).IsEqualTo((1, "2"));
    }

    [Test]
    public async Task Remove_MissingPartitionOrSlot_IsFalse()
    {
        // Arrange
        var store = new ItemStore();
        store.Set("p", One, [], 0);

        // Act
        var removed = (store.Remove("q", One) is not null, store.Remove("p", Two) is not null);

        // Assert
        await Assert.That((removed, store.Count)).IsEqualTo(((false, false), 1));
    }

    [Test]
    public async Task Remove_LastItemOfAPartition_DropsThePartition()
    {
        // Arrange
        var store = new ItemStore();
        store.Set("p", One, [], 0);
        store.Set("p", Two, [], 0);

        // Act
        var removed = store.Remove("p", One) is not null && store.Remove("p", Two) is not null;

        // Assert
        await Assert.That((removed, store.Partitions().Count(), store.Get("p", One))).IsEqualTo((true, 0, (Item?)null));
    }

    [Test]
    public async Task Partitions_SeveralInAnyOrder_AreInKeyOrder()
    {
        // Arrange
        var store = new ItemStore();
        foreach (var partition in new[] { "b", "a", "c" })
        {
            store.Set(partition, One, [], 0);
        }

        // Act
        var partitions = store.Partitions().Select(entry => entry.Key.AsString());

        // Assert
        await Assert.That(string.Join(",", partitions)).IsEqualTo("a,b,c");
    }

    [Test]
    public async Task Slots_ThreeLevels_OrderByEachInTurn()
    {
        // Arrange: the slots of an index, by index sort key, then table partition, then table sort key.
        var store = new ItemStore();
        SlotKey[] slots =
        [
            new("x", "b", AttributeValue.FromNumber("1")),
            new("x", "a", AttributeValue.FromNumber("2")),
            new("x", "a", AttributeValue.FromNumber("1")),
            new("w", "z", AttributeValue.FromNumber("9")),
        ];
        foreach (var slot in slots)
        {
            store.Set("p", slot, new Item { ["at"] = $"{slot.Sort.AsString()}{slot.TablePartition.AsString()}{slot.TableSort.AsNumber()}" }, 0);
        }

        // Act
        var order = store.Partition("p", null, forward: true, after: null).Select(entry => entry.Item["at"].AsString());

        // Assert
        await Assert.That(string.Join(",", order)).IsEqualTo("wz9,xa1,xa2,xb1");
    }

    [Test]
    public async Task SizeBytes_SetReplaceAndRemove_KeepsTheSum()
    {
        // Arrange
        var store = new ItemStore();
        store.Set("p", One, [], 10);
        store.Set("q", One, [], 20);

        // Act
        var replaced = store.Set("p", One, [], 15);
        store.Remove("q", One);

        // Assert
        await Assert.That((replaced is not null, store.SizeBytes)).IsEqualTo((true, 15L));
    }

    // The seek must give what a walk over every slot with the condition and the start gives, in both directions, for every operator.
    [Test]
    public async Task Partition_ConditionAndStart_GivesWhatAWalkGives()
    {
        // Arrange
        var store = new ItemStore();
        string[] sortKeys = ["a", "ab", "abc", "abd", "b", "ba", "c"];
        foreach (var sortKey in sortKeys)
        {
            store.Set("p", Slot(sortKey), new Item { ["sk"] = sortKey }, 0);
        }

        SortKeyRange?[] ranges =
        [
            null,
            new(SortKeyOperator.Equal, "abc"),
            new(SortKeyOperator.Equal, "abz"),
            new(SortKeyOperator.LessThan, "b"),
            new(SortKeyOperator.LessThanOrEqual, "b"),
            new(SortKeyOperator.GreaterThan, "ab"),
            new(SortKeyOperator.GreaterThanOrEqual, "ab"),
            new(SortKeyOperator.Between, "ab", "b"),
            new(SortKeyOperator.BeginsWith, "ab"),
            new(SortKeyOperator.BeginsWith, "z"),
        ];
        string?[] starts = [null, "a", "abc", "abz", "ba", "c"];
        var wrong = new List<string>();

        // Act
        foreach (var range in ranges)
        {
            foreach (var start in starts)
            {
                foreach (var forward in new[] { true, false })
                {
                    var order = forward ? sortKeys : [.. sortKeys.Reverse()];
                    var expected = order.Where(key => range is null || range.Admits(key))
                        .Where(key => start is null || (forward ? string.CompareOrdinal(key, start) > 0 : string.CompareOrdinal(key, start) < 0));
                    var actual = store.Partition("p", range, forward, start is null ? null : Slot(start)).Select(entry => entry.Item["sk"].AsString());
                    if (!expected.SequenceEqual(actual))
                    {
                        wrong.Add($"{range} {start} {forward}");
                    }
                }
            }
        }

        // Assert
        await Assert.That(wrong).IsEmpty();
    }

    private static SlotKey Slot(string sortKey) => new(sortKey, AttributeValue.Null, AttributeValue.Null);
}
