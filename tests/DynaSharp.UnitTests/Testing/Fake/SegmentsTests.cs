using DynaSharp.Testing.Fake;

namespace DynaSharp.UnitTests.Testing.Fake;

public sealed class SegmentsTests
{
    public static IEnumerable<Func<AttributeValue>> Partitions()
    {
        yield return () => "user-1";
        yield return () => AttributeValue.FromNumber("42");
        yield return () => AttributeValue.FromBinary([0xFF, 0x00]);
    }

    [Test]
    [MethodDataSource(nameof(Partitions))]
    public async Task Of_Partition_IsTheSameEachTimeAndInRange(AttributeValue partition)
    {
        // Arrange
        // Act
        var first = Segments.Of(partition, 7);
        var second = Segments.Of(partition, 7);

        // Assert
        await Assert.That((first == second, first is >= 0 and < 7)).IsEqualTo((true, true));
    }

    [Test]
    public async Task Of_OneSegment_IsZero()
    {
        // Arrange
        // Act
        var segment = Segments.Of("anything", 1);

        // Assert
        await Assert.That(segment).IsEqualTo(0);
    }

    // FNV-1a over the UTF-8 bytes, which the segments of an existing table must keep: a scan with segments of a table filled before an upgrade sees each item once.
    [Test]
    [Arguments("user-1")]
    [Arguments("12.5")]
    [Arguments("caf\u00e9 \u65e5\u672c \U0001F600")]
    [Arguments("lone \uD800 surrogate \uDC00")]
    public async Task Of_Text_IsTheHashOfItsUtf8Bytes(string text)
    {
        // Arrange
        var hash = 2166136261;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(text))
        {
            hash = (hash ^ b) * 16777619;
        }

        // Act
        var segment = Segments.Of(text, 1_000_003);

        // Assert
        await Assert.That(segment).IsEqualTo((int)(hash % 1_000_003));
    }
}
