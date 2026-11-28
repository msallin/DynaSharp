using DynaSharp.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DynaSharp.UnitTests.Generators;

/// <summary>The name of a type as its display string reads it, which <see cref="AttributeReader.IsNamed"/> compares without building one.</summary>
public sealed class AttributeReaderTests
{
    private const string Source = """
        namespace Shop.Mapping
        {
            public class Plain { }

            public interface IPair<TKey, TValue> { }

            public class Outer { public class Inner { } }

            public class Holder<T> { public IPair<T, int> Constructed = null!; public IPair<T, T> OverItself = null!; public IPair<T?, T> Nullable = null!; }
        }

        public class Global { }
        """;

    [Test]
    [Arguments("Shop.Mapping.Plain", "Shop.Mapping.Plain")]
    [Arguments("Shop.Mapping.Plain", "Shop.Mapping.Plai")]
    [Arguments("Shop.Mapping.Plain", "Mapping.Plain")]
    [Arguments("Shop.Mapping.Plain", "Plain")]
    [Arguments("Shop.Mapping.Plain", "XShop.Mapping.Plain")]
    [Arguments("Shop.Mapping.Plain", "Shop+Mapping.Plain")]
    [Arguments("Shop.Mapping.IPair`2", "Shop.Mapping.IPair<TKey, TValue>")]
    [Arguments("Shop.Mapping.IPair`2", "Shop.Mapping.IPair<TKey,TValue>")]
    [Arguments("Shop.Mapping.IPair`2", "Shop.Mapping.IPair<T, TValue>")]
    [Arguments("Shop.Mapping.IPair`2", "Shop.Mapping.IPair")]
    [Arguments("Shop.Mapping.IPair`2", "Shop.Mapping.IPair<TValue>")]
    [Arguments("Shop.Mapping.Outer+Inner", "Shop.Mapping.Outer.Inner")]
    [Arguments("Shop.Mapping.Outer+Inner", "Shop.Mapping.Inner")]
    [Arguments("Global", "Global")]
    [Arguments("Global", ".Global")]
    public async Task IsNamed_Type_IsWhatItsDisplayStringSays(string metadataName, string name)
    {
        // Arrange
        var type = Compilation().GetTypeByMetadataName(metadataName)!;

        // Act
        var named = AttributeReader.IsNamed(type, name);

        // Assert
        await Assert.That(named).IsEqualTo(type.ToDisplayString() == name);
    }

    [Test]
    [Arguments("OverItself", "Shop.Mapping.IPair<T, T>", true)]
    [Arguments("OverItself", "Shop.Mapping.IPair<T, TValue>", false)]
    [Arguments("Constructed", "Shop.Mapping.IPair<T, int>", false)]
    [Arguments("Nullable", "Shop.Mapping.IPair<T?, T>", false)]
    [Arguments("Nullable", "Shop.Mapping.IPair<T, T>", false)]
    public async Task IsNamed_ConstructedType_MatchesOnlyTypeParameters(string field, string name, bool expected)
    {
        // Arrange (a name of the generator holds no type but a type parameter in its brackets)
        var holder = Compilation().GetTypeByMetadataName("Shop.Mapping.Holder`1")!;
        var type = ((IFieldSymbol)holder.GetMembers(field)[0]).Type;

        // Act
        var named = AttributeReader.IsNamed(type, name);

        // Assert
        await Assert.That(named).IsEqualTo(expected);
    }

    [Test]
    [Arguments("Shop.Mapping", true)]
    [Arguments("Shop", false)]
    public async Task IsNamed_Namespace_ComparesItsFullName(string name, bool expected)
    {
        // Arrange
        var space = Compilation().GetTypeByMetadataName("Shop.Mapping.Plain")!.ContainingNamespace;

        // Act
        var named = AttributeReader.IsNamed(space, name);

        // Assert
        await Assert.That(named).IsEqualTo(expected);
    }

    private static CSharpCompilation Compilation() => GeneratorRun.CreateCompilation(Source, LanguageVersion.Latest);
}
