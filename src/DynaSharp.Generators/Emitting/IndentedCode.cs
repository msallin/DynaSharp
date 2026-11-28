using System.Globalization;
using System.Text;

namespace DynaSharp.Generators;

/// <summary>
/// Writes generated code as indented lines: an emitter says how deep a line goes and never spells the spaces. Lines end in <c>\n</c> on every platform,
/// so the output does not depend on the build machine.
/// </summary>
/// <param name="text">Where the code goes.</param>
/// <param name="depth">How deep it starts. The default is for members of a type: a body sits at one indent, however deep the type is nested.</param>
internal sealed class IndentedCode(StringBuilder text, int depth = 1)
{
    private const int IndentWidth = 4;

    private int _depth = depth;

    public void Line(string line) => text.Append(' ', _depth * IndentWidth).Append(line).Append('\n');

    public void Blank() => text.Append('\n');

    /// <summary>Writes the blank line between two members of a list, which the first one goes without.</summary>
    /// <param name="isFirst">Whether no member was written yet. It starts out <see langword="true"/> and this clears it.</param>
    public void Separate(ref bool isFirst)
    {
        if (!isFirst)
        {
            Blank();
        }

        isFirst = false;
    }

    /// <summary>Goes one level deeper where no brace does: the statements of a <c>case</c>, the arguments of a call.</summary>
    public void Indent() => _depth++;

    /// <summary>Ends what <see cref="Indent"/> started.</summary>
    public void Outdent() => _depth--;

    public void Open()
    {
        Line("{");
        Indent();
    }

    /// <summary>Ends what <see cref="Open"/> started.</summary>
    /// <param name="closer">The closing line, which is more than a brace after an initializer or a switch expression: <c>},</c> or <c>};</c>.</param>
    public void Close(string closer = "}")
    {
        Outdent();
        Line(closer);
    }

    /// <summary>
    /// Finds UTF-8 text among names: <c>switch (name.Length)</c>, a <c>case</c> per byte length, and in it a test per name of that length. A test compares the bytes, which it gives as
    /// the condition of an <c>if</c>, and leaves the case with a jump of its own when it matches; the case breaks when none does. Where more than two names share a length, a <c>switch</c> on the byte
    /// that tells most of them apart comes first, so that a name is compared with the one or two it can be, and a name that is none of them with nothing.
    /// </summary>
    /// <param name="span">The <c>ReadOnlySpan&lt;byte&gt;</c> to look up, as code.</param>
    /// <param name="items">What to look for.</param>
    /// <param name="name">The name of an item.</param>
    /// <param name="test">Writes the test of an item, given the condition that its name matches.</param>
    public void SwitchOnUtf8<T>(string span, IEnumerable<T> items, Func<T, string> name, Action<T, string> test)
    {
        Line($"switch ({span}.Length)");
        Open();
        foreach (var length in items.OrderBy(name, StringComparer.Ordinal).Select(item => (Item: item, Utf8: Encoding.UTF8.GetBytes(name(item)))).GroupBy(static item => item.Utf8.Length).OrderBy(static group => group.Key))
        {
            Line($"case {CodeText.Number(length.Key)}:");
            Indent();
            SwitchOnByte(span, [.. length], name, test);
            Line("break;");
            Outdent();
        }

        Close();
        Blank();
    }

    private static string ByteLiteral(byte value) =>
        value is >= 0x20 and < 0x7F and not (byte)'\'' and not (byte)'\\' ? $"(byte)'{(char)value}'" : "0x" + value.ToString("X2", CultureInfo.InvariantCulture);

    // Names of one length: the position where the most of them differ splits them, and each part that still holds more than two splits again. Names that differ in no byte
    // (enum members stored under one name) are tested one after the other, in ordinal order, so the first of them matches.
    private void SwitchOnByte<T>(string span, List<(T Item, byte[] Utf8)> names, Func<T, string> name, Action<T, string> test)
    {
        var position = -1;
        if (names.Count > 2)
        {
            var most = 1;
            for (var at = 0; at < names[0].Utf8.Length; at++)
            {
                var distinct = names.Select(named => named.Utf8[at]).Distinct().Count();
                if (distinct > most)
                {
                    (position, most) = (at, distinct);
                }
            }
        }

        if (position < 0)
        {
            foreach (var (item, _) in names)
            {
                test(item, $"global::System.MemoryExtensions.SequenceEqual({span}, {CodeText.Utf8(name(item))})");
            }

            return;
        }

        Line($"switch ({span}[{CodeText.Number(position)}])");
        Open();
        foreach (var part in names.GroupBy(named => named.Utf8[position]).OrderBy(static group => group.Key))
        {
            Line($"case {ByteLiteral(part.Key)}:");
            Indent();
            SwitchOnByte(span, [.. part], name, test);
            Line("break;");
            Outdent();
        }

        Close();
    }
}
