namespace DynaSharp.Mapping;

/// <summary>A value of a key input of one type. <see cref="KeyInputValues"/> lends it out and takes it back, so that holding a value of a value type costs no box.</summary>
/// <typeparam name="T">The type of the value.</typeparam>
internal sealed class KeyInputValue<T> : KeyInputValue
{
    /// <summary>Gets or sets the value.</summary>
    public T Value { get; set; } = default!;

    /// <inheritdoc/>
    internal override void Clear() => Value = default!;
}
