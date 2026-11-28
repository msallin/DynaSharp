using System.ComponentModel;

namespace DynaSharp.Expressions;

/// <summary>The condition <c>attribute_exists</c> or <c>attribute_not_exists</c>.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct AttributeExists : ICondition
{
    private readonly string _path;
    private readonly bool _exists;

    internal AttributeExists(string path, bool exists)
    {
        _path = path;
        _exists = exists;
    }

    /// <summary>Wraps the condition in a <see cref="Condition"/>, so it can be kept in a field or combined with <c>&amp;</c>, <c>|</c> and <c>!</c>.</summary>
    /// <param name="condition">The condition.</param>
    public static implicit operator Condition(AttributeExists condition) => Condition.Of(condition);

    /// <inheritdoc/>
    public void Render(ref ExpressionSink sink)
    {
        sink.Literal(_exists ? "attribute_exists("u8 : "attribute_not_exists("u8);
        sink.Path(_path);
        sink.Literal(")"u8);
    }
}
