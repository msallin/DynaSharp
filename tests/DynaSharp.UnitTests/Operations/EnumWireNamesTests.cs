using System.Text;
using System.Text.Json;
using DynaSharp.Operations;
using DynaSharp.Requests;

namespace DynaSharp.UnitTests.Operations;

public sealed class EnumWireNamesTests
{
    [Test]
    public async Task TryGetValue_NameOfAMember_ReturnsTheMember()
    {
        // Arrange
        var names = CreateKeyTypes();

        // Act
        var found = names.TryGetValue("RANGE", out var value);

        // Assert
        await Assert.That((found, value)).IsEqualTo((true, KeyType.Range));
    }

    [Test]
    [Arguments("RANGE", true, KeyType.Range)]
    [Arguments("\\u0052ANGE", true, KeyType.Range)]
    [Arguments("range", false, KeyType.Unknown)]
    [Arguments("SOMETHING_NEW", false, KeyType.Unknown)]
    public async Task TryRead_JsonString_ReadsTheMemberWhateverTheSpelling(string jsonText, bool expectedFound, KeyType expected)
    {
        // Arrange
        var names = CreateKeyTypes();
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes("\"" + jsonText + "\""));
        reader.Read();

        // Act
        var found = names.TryRead(ref reader, out var value);

        // Assert
        await Assert.That((found, value)).IsEqualTo((expectedFound, expected));
    }

    [Test]
    public async Task TryGetName_Member_ReturnsTheName()
    {
        // Arrange
        var names = CreateKeyTypes();

        // Act
        var found = names.TryGetName(KeyType.Range, out var name);

        // Assert
        await Assert.That((found, name)).IsEqualTo((true, "RANGE"));
    }

    [Test]
    public async Task Constructor_TwoMembersWithTheSameName_Throws()
    {
        // Arrange

        // Act
        var act = () => new EnumWireNames<KeyType>(nameof(KeyType), (KeyType.Hash, "KEY"), (KeyType.Range, "KEY"));

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
    }

    [Test]
    public async Task Constructor_TheSameMemberTwice_Throws()
    {
        // Arrange

        // Act
        var act = () => new EnumWireNames<KeyType>(nameof(KeyType), (KeyType.Hash, "HASH"), (KeyType.Hash, "RANGE"));

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
    }

    // Tables are built here and not taken from WireNames, whose static tables exist before a test runs.
    private static EnumWireNames<KeyType> CreateKeyTypes() =>
        new(nameof(KeyType), (KeyType.Hash, "HASH"), (KeyType.Range, "RANGE"));
}
