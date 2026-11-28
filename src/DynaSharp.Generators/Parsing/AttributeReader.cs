using Microsoft.CodeAnalysis;

namespace DynaSharp.Generators;

/// <summary>
/// Reads attribute data. Arguments that do not bind are compile errors, so every read tolerates them and returns null rather than
/// throwing: an exception in a generator becomes CS8785 and removes all output.
/// </summary>
internal static class AttributeReader
{
    /// <summary>
    /// Whether a type or a namespace is the one a name of the form of <see cref="WellKnownNames"/> gives, such as <c>DynaSharp.Mapping.KeyOnlyAttribute</c> or
    /// <c>DynaSharp.Mapping.IDynamoDbDocument&lt;TSelf&gt;</c>, which is what its display string reads, for a type that C# has no keyword for and with type parameters as its only type arguments.
    /// </summary>
    /// <remarks>It compares the parts of the symbol from the end of the name, because building the display string of every attribute and interface met costs more than all else the checks do.</remarks>
    public static bool IsNamed(ISymbol? symbol, string name) => symbol is not null && StartOf(symbol, name, name.Length) == 0;

    public static AttributeData? Find(ISymbol symbol, string name)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (IsNamed(attribute.AttributeClass, name))
            {
                return attribute;
            }
        }

        return null;
    }

    /// <summary>
    /// The attribute on a property, or on the property it overrides when the override has none of that kind: the mapping attributes are not inherited, and an override that left them out would
    /// otherwise map in another way than the property it overrides. The nearest one wins, so an override that has its own says more than its base.
    /// </summary>
    public static AttributeData? FindOnProperty(IPropertySymbol property, string name)
    {
        for (var current = property; current is not null; current = current.OverriddenProperty)
        {
            if (Find(current, name) is { } attribute)
            {
                return attribute;
            }
        }

        return null;
    }

    public static IEnumerable<AttributeData> FindAll(ISymbol symbol, string name)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (IsNamed(attribute.AttributeClass, name))
            {
                yield return attribute;
            }
        }
    }

    /// <summary>The string at a constructor position, or null.</summary>
    public static string? Text(AttributeData attribute, int index) =>
        index < attribute.ConstructorArguments.Length ? attribute.ConstructorArguments[index].Value as string : null;

    /// <summary>The strings of a constructor that takes <c>params string[]</c> and nothing else, none when the call passes null or does not bind, and an empty one for a null among them.</summary>
    public static IEnumerable<string> Texts(AttributeData attribute) =>
        attribute.ConstructorArguments
            .Where(static argument => !argument.IsNull)
            .SelectMany(static argument => argument.Values)
            .Select(static value => value.Value as string ?? string.Empty);

    /// <summary>The strings of a named array argument, null when it is not set or is null, and an empty one for a null among them.</summary>
    public static string[]? NamedTexts(AttributeData attribute, string name) =>
        attribute.NamedArguments.FirstOrDefault(argument => argument.Key == name) is { Key: not null, Value: { IsNull: false } value }
            ? [.. value.Values.Select(static element => element.Value as string ?? string.Empty)]
            : null;

    /// <summary>The string of a named argument, or null.</summary>
    public static string? Named(AttributeData attribute, string name) =>
        attribute.NamedArguments.FirstOrDefault(argument => argument.Key == name).Value.Value as string;

    /// <summary>The flag of an attribute that says yes by being there and no with <c>(false)</c>.</summary>
    public static bool IsEnabled(AttributeData attribute) => attribute.ConstructorArguments.FirstOrDefault().Value is not false;

    /// <summary>The number of a named argument, which is how an enum arrives, 0 when it is not set.</summary>
    public static int Number(AttributeData attribute, string name) =>
        attribute.NamedArguments.FirstOrDefault(argument => argument.Key == name).Value.Value is int number ? number : 0;

    /// <summary>The flag of a named argument, false when it is not set.</summary>
    public static bool Flag(AttributeData attribute, string name) =>
        attribute.NamedArguments.FirstOrDefault(argument => argument.Key == name).Value.Value is true;

    // Where the text of a symbol starts in name[..end], or -1: its type parameters as <T1, T2>, its name, and before a dot its containing type or namespace.
    private static int StartOf(ISymbol symbol, string name, int end)
    {
        if (symbol is INamedTypeSymbol { Arity: > 0 } generic)
        {
            end = Before(name, end, ">");
            for (var index = generic.TypeArguments.Length - 1; index >= 0 && end >= 0; index--)
            {
                end = generic.TypeArguments[index] is ITypeParameterSymbol { NullableAnnotation: not NullableAnnotation.Annotated } parameter
                    ? Before(name, Before(name, end, parameter.Name), index == 0 ? "<" : ", ")
                    : -1;
            }
        }

        end = Before(name, end, symbol.Name);
        var container = symbol.ContainingType ?? (ISymbol?)symbol.ContainingNamespace;
        if (end < 0 || container is null or INamespaceSymbol { IsGlobalNamespace: true })
        {
            return end;
        }

        end = Before(name, end, ".");
        return end < 0 ? -1 : StartOf(container, name, end);
    }

    private static int Before(string name, int end, string part) =>
        end >= part.Length && string.CompareOrdinal(name, end - part.Length, part, 0, part.Length) == 0 ? end - part.Length : -1;
}
