using System.ComponentModel;

namespace DynaSharp.Mapping;

/// <summary>A value of a key input, as an update holds it until its key attributes are written. <see cref="As{T}"/> gives it back with the type it was given.</summary>
/// <remarks>
/// <para><b>Lent.</b> A value lives until the update is sent or released, and then holds the next update's. Use it within the call that hands it over, and keep no reference to it.</para>
/// <para>Infrastructure: compatible only within a package version, because generated code comes from the generator of the same package.</para>
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class KeyInputValue
{
    private protected KeyInputValue()
    {
    }

    /// <summary>Gets the value, with the type it was given.</summary>
    /// <typeparam name="T">The type of the value, which is the type of the property without <c>?</c>.</typeparam>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidCastException"><typeparamref name="T"/> is not the type the value was given.</exception>
    public T As<T>() => this is KeyInputValue<T> typed ? typed.Value : throw new InvalidCastException($"The key input holds a value of another type than {typeof(T)}.");

    /// <summary>Lets go of the value, so that the holder keeps nothing alive while it waits for the next one.</summary>
    internal abstract void Clear();
}
