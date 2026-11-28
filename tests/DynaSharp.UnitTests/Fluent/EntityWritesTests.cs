using System.Reflection;
using DynaSharp.Fluent;
using DynaSharp.Mapping;

namespace DynaSharp.UnitTests.Fluent;

public sealed class EntityWritesTests
{
    // A key of literals is written once, from what the code of the entity writes; it has to be the text Format of its builder gives, escapes and all.
    [Test]
    public async Task LiteralKeys_EveryGeneratedEntityOfTheseTests_AreWhatFormatOfABuilderGives()
    {
        // Arrange
        var entities = typeof(EntityWritesTests).Assembly.GetTypes().Where(static type => type.GetNestedType("Keys") is not null && EntityInterface(type) is not null).ToList();

        // Act
        var strays = new List<string>();
        var compared = 0;
        foreach (var entity in entities)
        {
            var formats = Formats(entity);
            foreach (var literal in EntityWrites.Of(entity.FullName!, InfoOf(entity))?.LiteralKeys ?? [])
            {
                compared++;
                if (!formats.Contains(literal.Value))
                {
                    strays.Add($"{entity.Name}.{literal.AttributeName} = {literal.Value}");
                }
            }
        }

        // Assert
        await Assert.That((strays.Count, compared > 0)).IsEqualTo((0, true));
    }

    private static Type? EntityInterface(Type type) =>
        type.GetInterfaces().FirstOrDefault(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IDynamoDbEntity<>) && candidate.GenericTypeArguments[0] == type);

    private static DynamoDbEntityInfo InfoOf(Type entity)
    {
        var map = entity.GetInterfaceMap(EntityInterface(entity)!);
        var getter = map.TargetMethods[Array.FindIndex(map.InterfaceMethods, static method => method.Name == "get_Info")];
        return (DynamoDbEntityInfo)getter.Invoke(null, null)!;
    }

    private static HashSet<string> Formats(Type entity) =>
    [
        .. entity.GetNestedType("Keys")!.GetNestedTypes()
            .Select(static builder => builder.GetMethod("Format", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes))
            .OfType<MethodInfo>()
            .Select(static format => (string)format.Invoke(null, null)!),
    ];
}
