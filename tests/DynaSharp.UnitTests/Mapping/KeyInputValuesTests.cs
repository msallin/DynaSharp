using DynaSharp.Mapping;

namespace DynaSharp.UnitTests.Mapping;

public sealed class KeyInputValuesTests
{
    [Test]
    public async Task As_TypeItWasGiven_GivesTheValueBack()
    {
        // Arrange
        var values = new KeyInputValues();

        // Act
        var value = values.Of(DateOnly.MinValue).As<DateOnly>();

        // Assert
        await Assert.That(value).IsEqualTo(DateOnly.MinValue);
    }

    [Test]
    public async Task As_OtherType_ThrowsInvalidCastException()
    {
        // Arrange
        var held = new KeyInputValues().Of(7);

        // Act
        var act = () => held.As<long>();

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidCastException>().WithMessage("The key input holds a value of another type than System.Int64.", StringComparison.Ordinal);
    }

    [Test]
    public async Task Of_AfterRelease_FillsTheHolderOfThatTypeAgain()
    {
        // Arrange
        var values = new KeyInputValues();
        var first = values.Of(1);
        _ = values.Of("a");
        values.Release();

        // Act
        var second = values.Of(2);

        // Assert
        await Assert.That((ReferenceEquals(first, second), second.As<int>())).IsEqualTo((true, 2));
    }
}
