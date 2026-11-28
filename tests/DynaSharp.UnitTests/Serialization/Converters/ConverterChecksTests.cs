using System.Text.Json;
using DynaSharp.Serialization;

namespace DynaSharp.UnitTests.Serialization;

public sealed class ConverterChecksTests
{
    public static IEnumerable<Func<(ArgumentException Exception, bool Refused)>> Failures() =>
    [
        () => (new UnspecifiedDateTimeException("value"), true),
        () => (new NonFiniteNumberException("value", double.NaN), true),
        () => (new EmptySetException("value"), true),
        () => (new EmptyMapNameException("value"), true),
        () => (new ArgumentException("Another failure.", "value"), false),
        () => (new ArgumentOutOfRangeException("value"), false),
        () => (new ArgumentNullException("value"), false),
    ];

    [Test]
    [MethodDataSource(nameof(Failures))]
    public async Task IsRefusedValue_Exception_IsTrueForTheRefusalsOfTheBuiltInsAlone(ArgumentException exception, bool refused)
    {
        // Arrange
        // Act
        var found = ConverterChecks.IsRefusedValue(exception);

        // Assert
        await Assert.That(found).IsEqualTo(refused);
    }

    [Test]
    public async Task ToAttributeValue_Number_KeepsItsType()
    {
        // Arrange, Act
        var value = ConverterChecks.ToAttributeValue<long, NumberConverter<long>>(42);

        // Assert
        await Assert.That(value).IsEqualTo(AttributeValue.FromNumber("42"));
    }

    [Test]
    public async Task ToAttributeValue_Bytes_KeepsItsType()
    {
        // Arrange, Act
        var value = ConverterChecks.ToAttributeValue<byte[], BinaryConverter>([1, 2]);

        // Assert
        await Assert.That(value).IsEqualTo(AttributeValue.FromBinary([1, 2]));
    }

    [Test]
    public async Task ToAttributeValue_LongerThanTheFirstBuffer_ComesBackWhole()
    {
        // Arrange
        var text = new string('a', 100_000);

        // Act
        var value = ConverterChecks.ToAttributeValue<string, StringConverter>(text);

        // Assert
        await Assert.That(value.AsString()).IsEqualTo(text);
    }

    [Test]
    [Arguments(AttributeType.String)]
    [Arguments(AttributeType.Number)]
    [Arguments(AttributeType.Binary)]
    [Arguments(AttributeType.Boolean)]
    [Arguments(AttributeType.Null)]
    [Arguments(AttributeType.List)]
    [Arguments(AttributeType.Map)]
    [Arguments(AttributeType.StringSet)]
    [Arguments(AttributeType.NumberSet)]
    [Arguments(AttributeType.BinarySet)]
    public async Task Expect_SameType_DoesNotThrow(AttributeType type)
    {
        // Arrange
        // Act
        var act = () => ConverterChecks.Expect(type, type);

        // Assert
        await Assert.That(act).ThrowsNothing();
    }

    [Test]
    public async Task Expect_OtherType_ThrowsJsonExceptionNamingBothTypes()
    {
        // Arrange
        // Act
        var act = () => ConverterChecks.Expect(AttributeType.Null, AttributeType.Number);

        // Assert
        await Assert.That(act).ThrowsExactly<JsonException>()
            .WithMessage("Expected a DynamoDB attribute value of type Number but found Null.", StringComparison.Ordinal);
    }

    [Test]
    public async Task Expect_NoneFoundWhereASetIsExpected_ThrowsJsonException()
    {
        // Arrange
        // Act
        var act = () => ConverterChecks.Expect(AttributeType.None, AttributeType.StringSet);

        // Assert
        await Assert.That(act).ThrowsExactly<JsonException>()
            .WithMessage("Expected a DynamoDB attribute value of type StringSet but found None.", StringComparison.Ordinal);
    }

    [Test]
    public async Task ExpectDiscriminator_SameValue_ReadsPastTheAttribute()
    {
        // Arrange
        // Act
        var next = Check("""{"_type":{"S":"ORDER"},"next":{"N":"1"}}""", "ORDER"u8.ToArray());

        // Assert
        await Assert.That(next).IsEqualTo("next");
    }

    [Test]
    public async Task ExpectDiscriminator_OtherValue_NamesTheTypeFound()
    {
        // Arrange
        // Act
        var act = () => Check("""{"_type":{"S":"INVOICE"}}""", "ORDER"u8.ToArray());

        // Assert
        await Assert.That(act).ThrowsExactly<DynamoDbMappingException>()
            .WithMessage("The item is of type \"INVOICE\", so it cannot be read as Order.", StringComparison.Ordinal);
    }

    [Test]
    public async Task ExpectDiscriminator_NotAString_ThrowsJsonException()
    {
        // Arrange
        // Act
        var act = () => Check("""{"_type":{"N":"1"}}""", "ORDER"u8.ToArray());

        // Assert
        await Assert.That(act).ThrowsExactly<JsonException>();
    }

    [Test]
    [Arguments("""{"sk":{"S":"a"}}""")]
    [Arguments("""{"pk":{"N":"1"}}""")]
    public async Task TryFindString_NoStringUnderTheName_ReturnsFalse(string json)
    {
        // Arrange
        // Act
        var found = TestJson.Read(json, static (ref reader) =>
        {
            reader.ReadStartItem();
            return ConverterChecks.TryFindString(reader, "pk"u8, out var text) || !text.IsEmpty;
        });

        // Assert
        await Assert.That(found).IsFalse();
    }

    [Test]
    public async Task TryFindValue_ValueUnderTheName_ReadsItThroughTheConverter()
    {
        // Arrange
        // Act
        var found = TestJson.Read("""{"sk":{"S":"a"},"pk":{"N":"7"}}""", static (ref reader) =>
        {
            reader.ReadStartItem();
            return (ConverterChecks.TryFindValue<int, NumberConverter<int>>(reader, "pk"u8, out var value), value);
        });

        // Assert
        await Assert.That(found).IsEqualTo((true, 7));
    }

    [Test]
    [Arguments("""{"sk":{"N":"7"}}""")]
    [Arguments("""{"pk":{"S":"seven"}}""")]
    public async Task TryFindValue_NoValueTheConverterReads_ReturnsFalse(string json)
    {
        // Arrange
        // Act
        var found = TestJson.Read(json, static (ref reader) =>
        {
            reader.ReadStartItem();
            return ConverterChecks.TryFindValue<int, NumberConverter<int>>(reader, "pk"u8, out var value) || value != 0;
        });

        // Assert
        await Assert.That(found).IsFalse();
    }

    [Test]
    public async Task TryFindValue_NullTheConverterReads_ReturnsFalse()
    {
        // Arrange
        // Act
        var found = TestJson.Read("""{"pk":{"NULL":true}}""", static (ref reader) =>
        {
            reader.ReadStartItem();
            return ConverterChecks.TryFindValue<string?, NullableReferenceConverter<string, StringConverter>>(reader, "pk"u8, out _);
        });

        // Assert
        await Assert.That(found).IsFalse();
    }

    [Test]
    public async Task WriteElement_NullBinarySetElement_ThrowsArgumentNullException()
    {
        // Arrange
        // Act
        var act = () => TestJson.Write(static w => BinarySetElement.WriteElement(w, null!));

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentNullException>().WithParameterName("value");
    }

    private static string Check(string json, byte[] expected) => TestJson.Read(json, (ref reader) =>
    {
        reader.ReadStartItem();
        reader.TryReadAttributeName();
        ConverterChecks.ExpectDiscriminator(ref reader, expected, "Order", "_type");
        reader.TryReadAttributeName();
        return reader.GetAttributeName();
    });
}
