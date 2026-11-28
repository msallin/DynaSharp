using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DynaSharp.Generators;

/// <summary>The rules about a type as a whole, before its members are looked at.</summary>
internal static class TypeRules
{
    private const string IndexesClass = "Indexes";

    private const string TableNameConstant = "TableName";

    /// <summary>Checks the declaration.</summary>
    /// <returns>False when the type cannot be analyzed further.</returns>
    public static bool Check(GeneratorAttributeSyntaxContext context, INamedTypeSymbol type, MappedKind kind, DiagnosticBag bag, Spot spot)
    {
        var other = kind == MappedKind.Entity ? WellKnownNames.DocumentAttribute : WellKnownNames.EntityAttribute;
        if (AttributeReader.Find(type, other) is not null)
        {
            // Both attributes fire the pipeline, so one of the two runs reports and the other stays silent.
            bag.MarkBroken();
            if (kind == MappedKind.Entity)
            {
                bag.Report(Descriptors.EntityAndDocument, spot, type.Name);
            }

            return false;
        }

        if (Unmappable(type, kind) is { } reason)
        {
            bag.Report(Descriptors.UnmappableType, spot, type.Name, reason);
            return false;
        }

        if (!IsPartial(type))
        {
            bag.Report(Descriptors.NotPartial, spot, type.Name);
        }

        var language = ((CSharpParseOptions)context.TargetNode.SyntaxTree.Options).LanguageVersion;
        if (language < LanguageVersion.CSharp13)
        {
            bag.Report(Descriptors.LanguageVersionTooLow, spot, language.ToDisplayString());
        }

        if (!AnnotatesNullability(context))
        {
            bag.Report(Descriptors.NullableContextDisabled, spot, type.Name);
        }

        // Both kinds get Attrs, because a nested document is addressed through the handles of its own type. Only an entity has keys.
        if (kind == MappedKind.Entity)
        {
            CheckReservedMember(type, Names.KeysClass, bag, spot);
            CheckReservedMember(type, IndexesClass, bag, spot);
            if (TableNames.Of(type) is not null)
            {
                CheckReservedMember(type, TableNameConstant, bag, spot);
            }
        }

        CheckReservedMember(type, Names.HandlesClass, bag, spot);

        // No member can show this: the class would be a member of a type with its own name, and that is CS0542 in the generated file.
        if (HasNameOfGeneratedClass(type, kind))
        {
            bag.Report(Descriptors.NamedLikeGeneratedClass, spot, type.Name);
        }

        CheckTakenOverNames(type, kind, context.SemanticModel, bag);
        return true;
    }

    /// <summary>Whether nullable annotations are enabled where the attributed part of the type is declared.</summary>
    public static bool AnnotatesNullability(GeneratorAttributeSyntaxContext context) =>
        context.SemanticModel.GetNullableContext(context.TargetNode.SpanStart).AnnotationsEnabled();

    /// <summary>
    /// Whether the type is a C# 15 union: a <c>union</c> declaration or a type with <c>[Union]</c>. Read from the symbol, so a compiler older than the syntax still sees it in a referenced
    /// assembly, and the generator needs no syntax of C# 15.
    /// </summary>
    public static bool IsUnion(ITypeSymbol type) =>
        AttributeReader.Find(type, WellKnownNames.UnionAttribute) is not null
        || type.AllInterfaces.Any(static candidate => AttributeReader.IsNamed(candidate, WellKnownNames.UnionInterface));

    public static bool HidesKeys(INamedTypeSymbol type) => HidesInherited(type, Names.KeysClass, WellKnownNames.EntityAttribute);

    public static bool HidesAttrs(INamedTypeSymbol type) =>
        HidesInherited(type, Names.HandlesClass, WellKnownNames.EntityAttribute) || HidesInherited(type, Names.HandlesClass, WellKnownNames.DocumentAttribute);

    // A base entity has the constant only if it declares a table, on itself or through its assembly.
    public static bool HidesTableName(INamedTypeSymbol type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.GetMembers(TableNameConstant).Length > 0 || (AttributeReader.Find(current, WellKnownNames.EntityAttribute) is not null && TableNames.Of(current) is not null))
            {
                return true;
            }
        }

        return false;
    }

    // Unlike the other two, a base entity has this class only if it declares an index.
    public static bool HidesIndexes(INamedTypeSymbol type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.GetMembers(IndexesClass).Length > 0 || (AttributeReader.Find(current, WellKnownNames.EntityAttribute) is not null && DeclaresIndex(current)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool DeclaresIndex(INamedTypeSymbol type) =>
        AttributeReader.Find(type, WellKnownNames.GlobalIndexKeyAttribute) is not null || AttributeReader.Find(type, WellKnownNames.LocalIndexKeyAttribute) is not null;

    // Which classes a type gets decides this: a document named Keys has no Keys class, and neither has an entity without an index an Indexes class.
    private static bool HasNameOfGeneratedClass(INamedTypeSymbol type, MappedKind kind) => type.Name switch
    {
        Names.HandlesClass => true,
        Names.KeysClass => kind == MappedKind.Entity,
        IndexesClass => kind == MappedKind.Entity && DeclaresIndex(type),
        TableNameConstant => kind == MappedKind.Entity && TableNames.Of(type) is not null,
        _ => false,
    };

    private static string? Unmappable(INamedTypeSymbol type, MappedKind kind)
    {
        // First, since a union is also a struct, and may be generic: the generated mapping would read and write its fields, not the value it holds. An entity's types
        // are entities read together; a document is a property's value, which a converter stores.
        if (IsUnion(type))
        {
            return kind == MappedKind.Entity
                ? "it is a union. Map each of its types instead, and read them together with Of<T1, T2>()"
                : "it is a union. Store a property of it with a converter instead: a [DynamoDbConverter] with an IDynamoDbConverter<T> of it";
        }

        if (type.TypeKind == TypeKind.Interface)
        {
            return "it is an interface";
        }

        if (type.IsStatic)
        {
            return "it is static";
        }

        if (type.IsAbstract)
        {
            return "it is abstract";
        }

        if (type.IsGenericType)
        {
            return "it is generic";
        }

        if (type.IsRefLikeType)
        {
            return "it is a ref struct";
        }

        return IsFileLocal(type) ? "it is file-local" : null;
    }

    // The generated part goes into a file of its own, and a part of a file-local type in another file is another type. That holds for what is nested in one too.
    private static bool IsFileLocal(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (current.IsFileLocal)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPartial(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            var isPartial = current.DeclaringSyntaxReferences
                .Any(static reference => ((TypeDeclarationSyntax)reference.GetSyntax()).Modifiers.Any(SyntaxKind.PartialKeyword));
            if (!isPartial)
            {
                return false;
            }
        }

        return true;
    }

    // The members generated into the type: Attrs into each, Keys into an entity, Indexes into an entity with an index of its own or of a base, and TableName into an entity that declares a table.
    private static List<string> GeneratedMembers(INamedTypeSymbol type, MappedKind kind)
    {
        List<string> members = [Names.HandlesClass];
        if (kind == MappedKind.Document)
        {
            return members;
        }

        members.Add(Names.KeysClass);
        if (DeclaresIndex(type) || HidesIndexes(type))
        {
            members.Add(IndexesClass);
        }

        if (TableNames.Of(type) is not null)
        {
            members.Add(TableNameConstant);
        }

        return members;
    }

    // DYNA043. Inside the type a simple name finds the generated member before a type or a member of that name outside it, so with an enum Keys, `public Keys Key { get; set; }` would name the class,
    // and with `using static Names;`, `Table = TableName` would name the constant of the type. The generated member is not in this compilation, so a name that binds to something outside the type is
    // one it would take over. A local or a parameter is found before the members of the type, so the generated one does not take it over;
    // a method of that name outside is left to the compiler.
    private static void CheckTakenOverNames(INamedTypeSymbol type, MappedKind kind, SemanticModel targetModel, DiagnosticBag bag)
    {
        var generated = GeneratedMembers(type, kind);
        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            var declaration = reference.GetSyntax();
            SemanticModel? model = null;
            foreach (var name in declaration.DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (!generated.Contains(name.Identifier.ValueText) || IsAfterADot(name) || IsTheDeclaredTable(name))
                {
                    continue;
                }

                // A new model of a tree binds it from the start, so the part of the attribute reuses the one it came with.
                model ??= declaration.SyntaxTree == targetModel.SyntaxTree ? targetModel : targetModel.Compilation.GetSemanticModel(declaration.SyntaxTree);
                if (model.GetSymbolInfo(name).Symbol is { } target && TakenOverName(target, type) is { } full)
                {
                    var what = name.Identifier.ValueText == TableNameConstant ? "constant" : "class";
                    bag.Report(Descriptors.NameTakenOverByGeneratedClass, Spot.Of(name.GetLocation()), full, [name.Identifier.ValueText, full, type.Name, what]);
                }
            }
        }
    }

    // The name in full of what a simple name inside the type binds to, when a generated member would take it over: a type, a namespace or a member outside the type.
    private static string? TakenOverName(ISymbol target, INamedTypeSymbol type) => target switch
    {
        _ when SymbolEqualityComparer.Default.Equals(target.ContainingSymbol, type) => null,
        INamespaceOrTypeSymbol namespaceOrType => namespaceOrType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
        IFieldSymbol or IPropertySymbol => target.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "." + target.Name,
        _ => null,
    };

    // [DynamoDbEntity(Table = TableName)]: the constant would give the very value the argument declares, so the name may stand for it.
    private static bool IsTheDeclaredTable(IdentifierNameSyntax name) =>
        name.Identifier.ValueText == TableNameConstant && name.Parent is AttributeArgumentSyntax { NameEquals.Name.Identifier.ValueText: WellKnownNames.TableArgument };

    // Only a name that starts a lookup can be taken over: `Shop.Keys` and `x.Keys` look in what stands before the dot, and the alias of `alias::Keys` is no type.
    private static bool IsAfterADot(IdentifierNameSyntax name) => name.Parent switch
    {
        QualifiedNameSyntax qualified => qualified.Right == name,
        MemberAccessExpressionSyntax access => access.Name == name,
        AliasQualifiedNameSyntax => true,
        _ => false,
    };

    private static void CheckReservedMember(INamedTypeSymbol type, string name, DiagnosticBag bag, Spot spot)
    {
        foreach (var member in type.GetMembers(name))
        {
            bag.Report(Descriptors.MemberConflict, Spot.Of(member, spot), name, type.Name);
        }
    }

    // A generated class of a base type is not visible in the semantic model of this compilation, so the attribute counts as well.
    private static bool HidesInherited(INamedTypeSymbol type, string name, string generatingAttribute)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (AttributeReader.Find(current, generatingAttribute) is not null || current.GetMembers(name).Length > 0)
            {
                return true;
            }
        }

        return false;
    }
}
