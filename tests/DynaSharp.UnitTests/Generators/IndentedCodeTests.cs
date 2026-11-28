using System.Text;
using DynaSharp.Generators;

namespace DynaSharp.UnitTests.Generators;

public sealed class IndentedCodeTests
{
    [Test]
    public async Task SwitchOnUtf8_NamesThatDifferOnlyInBytesThatAreNoCharacterLiteral_SwitchesOnTheirValue()
    {
        // Arrange (Ä, Ö and Ü share their first byte, and a quote and a backslash need escapes in a character literal)
        var body = new StringBuilder();
        var code = new IndentedCode(body, depth: 0);
        string[] names = ["Ä", "Ö", "Ü", "a'", "a\\", "a\n"];

        // Act
        code.SwitchOnUtf8("name", names, static name => name, (name, matches) => code.Line($"if ({matches}) return {CodeText.Literal(name)};"));

        // Assert
        await Assert.That(body.ToString()).Contains("switch (name[1])").And.Contains("case 0x0A:").And.Contains("case 0x27:").And.Contains("case 0x5C:").And.Contains("case 0x84:").And.Contains("case 0x96:").And.Contains("case 0x9C:");
    }

    [Test]
    [Arguments("x", "x", "x")]
    [Arguments("", "", "")]
    [Arguments("ab", "ab", "ab", "ac")]
    public async Task SwitchOnUtf8_NamesThatDifferInNoByte_TestsEachInTurn(params string[] names)
    {
        // Arrange (enum members can be stored under one name)
        ArgumentNullException.ThrowIfNull(names);
        var body = new StringBuilder();
        var code = new IndentedCode(body, depth: 0);
        var tests = 0;

        // Act
        code.SwitchOnUtf8("name", names, static name => name, (name, matches) => tests++);

        // Assert
        await Assert.That(tests).IsEqualTo(names.Length);
    }

    [Test]
    public async Task SwitchOnUtf8_ThreeNamesOfOneLength_ComparesEachInTheCaseOfItsByte()
    {
        // Arrange (pk and sk share their second byte, so the first one tells all three apart)
        var body = new StringBuilder();
        var code = new IndentedCode(body, depth: 0);
        string[] names = ["sk", "pk", "id"];

        // Act
        code.SwitchOnUtf8("name", names, static name => name, (name, matches) => code.Line($"if ({matches}) return {CodeText.Literal(name)};"));

        // Assert
        await Assert.That(body.ToString()).IsEqualTo(
            """
            switch (name.Length)
            {
                case 2:
                    switch (name[0])
                    {
                        case (byte)'i':
                            if (global::System.MemoryExtensions.SequenceEqual(name, "id"u8)) return "id";
                            break;
                        case (byte)'p':
                            if (global::System.MemoryExtensions.SequenceEqual(name, "pk"u8)) return "pk";
                            break;
                        case (byte)'s':
                            if (global::System.MemoryExtensions.SequenceEqual(name, "sk"u8)) return "sk";
                            break;
                    }
                    break;
            }


            """.ReplaceLineEndings("\n"));
    }
}
