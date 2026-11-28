using System.ComponentModel;

namespace DynaSharp.Mapping;

/// <summary>Lends out the holders of key input values for one update, which <see cref="Of{T}"/> fills. The update takes them all back when it is sent or released.</summary>
/// <remarks>Infrastructure: compatible only within a package version, because generated code comes from the generator of the same package.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class KeyInputValues
{
    // An update holds a handful of values, so a linear search finds a free holder of the type faster than a lookup would.
    private readonly List<KeyInputValue> _free = [];

    private readonly List<KeyInputValue> _lent = [];

    internal KeyInputValues()
    {
    }

    /// <summary>Holds a value for the update, with its type.</summary>
    /// <typeparam name="T">The type of the value, which is the type of the property without <c>?</c>.</typeparam>
    /// <param name="value">The value.</param>
    /// <returns>The holder, valid until the update is sent or released.</returns>
    public KeyInputValue Of<T>(T value)
    {
        KeyInputValue<T>? holder = null;
        for (var i = _free.Count - 1; i >= 0; i--)
        {
            if (_free[i] is KeyInputValue<T> free)
            {
                holder = free;
                _free[i] = _free[^1];
                _free.RemoveAt(_free.Count - 1);
                break;
            }
        }

        holder ??= new KeyInputValue<T>();
        holder.Value = value;
        _lent.Add(holder);
        return holder;
    }

    /// <summary>Takes back every holder lent out since the last call.</summary>
    internal void Release()
    {
        foreach (var holder in _lent)
        {
            holder.Clear();
            _free.Add(holder);
        }

        _lent.Clear();
    }
}
