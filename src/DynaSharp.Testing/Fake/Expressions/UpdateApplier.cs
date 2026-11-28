namespace DynaSharp.Testing.Fake;

/// <summary>
/// Applies the actions of an <c>UpdateExpression</c> to an item, with the rules of the Developer Guide, "Update expressions". Every value of <c>SET</c> is read from the item as it was
/// before the update, so <c>REMOVE a SET b = a</c> moves <c>a</c> to <c>b</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Every step of a path but the last must exist: <c>SET a.b = :v</c> without <c>a</c> is a <c>ValidationException</c>, so is a step into a value of the wrong kind. A list index
/// past the end appends to the list for <c>SET</c> and <c>ADD</c>, and does nothing for <c>REMOVE</c> and <c>DELETE</c>.</item>
/// <item><c>ADD</c> to a missing path writes the value; to a number it adds, with all 38 digits; to a set of its type it adds the elements. <c>DELETE</c> takes elements out of a set
/// of its type, and an empty set goes. Any other type at the path is a <c>ValidationException</c>.</item>
/// <item>Several <c>REMOVE</c> of one list remove the elements of the indexes the list had before the update. Several elements past the end of one list are appended in the order of
/// their indexes, whatever the order of the expression: <c>SET l[11] = :b, l[10] = :a</c> on <c>[x, y]</c> gives <c>[x, y, :a, :b]</c>.</item>
/// <item>The key attributes cannot be changed. An update that creates the item starts from the key.</item>
/// </list>
/// <c>UPDATED_OLD</c> and <c>UPDATED_NEW</c> hold only the paths the actions named, as fragments, the way a <c>ProjectionExpression</c> returns them: <c>SET a.b = :v</c> on a map <c>a</c> returns <c>a</c>
/// with <c>b</c> alone, and a list element comes inside its list. The old values are those of the paths of the actions before the update, none where there is no item. The new values are those
/// of the paths the actions took, so an element appended to a list, or one behind a removed element, shows at its index in the new item. A path only a <c>REMOVE</c> touched is not in <c>UPDATED_NEW</c>. Real DynamoDB does this (the Parity Suite);
/// DynamoDB Local returns the top-level attributes whole instead.
/// </remarks>
internal static class UpdateApplier
{
    private const string IncorrectType = "An operand in the update expression has an incorrect data type";

    /// <summary>Applies the actions.</summary>
    /// <param name="actions">The actions, which the parser checked not to overlap.</param>
    /// <param name="current">The item, or <see langword="null"/> where there is none.</param>
    /// <param name="key">The key of the request.</param>
    /// <param name="updatedPaths"><see langword="true"/> to give the updated paths, which only <c>UPDATED_OLD</c> and <c>UPDATED_NEW</c> return.</param>
    /// <returns>The new item, and the updated paths before and after, or <see langword="null"/> for those when not asked for.</returns>
    /// <exception cref="FakeError">A <c>ValidationException</c> for an update DynamoDB rejects on this item.</exception>
    public static (Item NewImage, Item? UpdatedOld, Item? UpdatedNew) Apply(IReadOnlyList<UpdateAction> actions, Item? current, Item key, bool updatedPaths)
    {
        foreach (var action in actions)
        {
            if (key.ContainsKey(action.Path.Root))
            {
                throw FakeError.Validation($"One or more parameter values were invalid: Cannot update attribute {action.Path.Root}. This attribute is part of the key");
            }
        }

        var original = current ?? key;
        var image = new Item(original);
        var updated = new List<DocumentPath>();

        // The values first, all on the item as it was; then the changes, the removals last and from the highest index down, so that each index still means what it meant.
        var changes = actions.Where(static action => action is not UpdateAction.Remove)
            .Select(action => (action.Path, Change: ChangeOf(action, original)))
            .ToList();
        OrderElementsOfEachList(changes);
        var removals = actions.OfType<UpdateAction.Remove>().Select(static action => action.Path).OrderByDescending(static path => path, PathOrder.Instance);
        foreach (var (path, change) in changes)
        {
            var effective = Modify(image, path, change);
            if (effective.Count == path.Segments.Count)
            {
                updated.Add(new DocumentPath(effective));
            }
        }

        foreach (var path in removals)
        {
            if (!IsPastTheEndBefore(path, original))
            {
                Modify(image, path, static _ => null);
                ShiftAfterRemoval(updated, path);
            }
        }

        if (!updatedPaths)
        {
            return (image, null, null);
        }

        var before = current is null ? [] : new Projection([.. actions.Select(static action => action.Path)]).Apply(current);
        return (image, before, new Projection(updated).Apply(image));
    }

    // Elements past the end of one list are appended in the order of their indexes, not of the expression: SET l[11] = :b, l[10] = :a on a list of two appends :a, then :b
    // (DynamoDB Local). The changes of the elements of each list swap places among themselves, from the lowest index up, and every other change keeps its place.
    private static void OrderElementsOfEachList(List<(DocumentPath Path, Func<AttributeValue?, AttributeValue?> Change)> changes)
    {
        var lists = changes.Select(static (change, position) => (change, position))
            .Where(static entry => entry.change.Path.Segments[^1].IsIndex)
            .GroupBy(static entry => string.Join('\0', entry.change.Path.Segments.SkipLast(1).Select(static segment => segment.IsIndex ? $"[{segment.Index}]" : "." + segment.Name)));
        foreach (var list in lists)
        {
            var positions = list.Select(static entry => entry.position).ToList();
            var ordered = list.Select(static entry => entry.change).OrderBy(static change => change.Path.Segments[^1].Index).ToList();
            for (var i = 0; i < positions.Count; i++)
            {
                changes[positions[i]] = ordered[i];
            }
        }
    }

    private static Func<AttributeValue?, AttributeValue?> ChangeOf(UpdateAction action, Item original)
    {
        switch (action)
        {
            case UpdateAction.Set set:
                var value = Evaluate(set.Value, original);
                return _ => value;
            case UpdateAction.Add add:
                return old => Add(old, add.Value);
            default:
                var delete = (UpdateAction.Delete)action;
                return old => Delete(old, delete.Value);
        }
    }

    private static AttributeValue Evaluate(Operand operand, Item item) => operand switch
    {
        Operand.Attribute attribute => attribute.Path.TryResolve(item, out var value)
            ? value
            : throw FakeError.Validation("The provided expression refers to an attribute that does not exist in the item"),
        Operand.Constant constant => constant.Value,
        Operand.IfNotExists ifNotExists => ifNotExists.Path.TryResolve(item, out var existing) ? existing : Evaluate(ifNotExists.Fallback, item),
        Operand.ListAppend append => ListAppend(Evaluate(append.First, item), Evaluate(append.Second, item)),
        _ => Sum((Operand.Sum)operand, item),
    };

    private static AttributeValue ListAppend(AttributeValue first, AttributeValue second) =>
        first.Type == AttributeType.List && second.Type == AttributeType.List
            ? AttributeValue.FromList(first.AsList().Concat(second.AsList()))
            : throw FakeError.Validation(IncorrectType);

    private static AttributeValue Sum(Operand.Sum sum, Item item)
    {
        var left = Evaluate(sum.Left, item);
        var right = Evaluate(sum.Right, item);
        if (left.Type != AttributeType.Number || right.Type != AttributeType.Number)
        {
            throw FakeError.Validation(IncorrectType);
        }

        var x = DecimalNumber.Parse(left.AsNumber());
        var y = DecimalNumber.Parse(right.AsNumber());
        return AttributeValue.FromNumber((sum.Subtract ? x.Subtract(y) : x.Add(y)).ToString());
    }

    private static AttributeValue Add(AttributeValue? old, AttributeValue value)
    {
        if (old is not { } existing)
        {
            return value;
        }

        if (existing.Type != value.Type)
        {
            throw FakeError.Validation(IncorrectType);
        }

        if (value.Type == AttributeType.Number)
        {
            return AttributeValue.FromNumber(DecimalNumber.Parse(existing.AsNumber()).Add(DecimalNumber.Parse(value.AsNumber())).ToString());
        }

        var elements = AttributeSets.Elements(existing).ToList();
        elements.AddRange(AttributeSets.Elements(value).Where(element => !elements.Any(known => AttributeComparer.AreEqual(known, element))));
        return AttributeSets.Create(value.Type, elements);
    }

    private static AttributeValue? Delete(AttributeValue? old, AttributeValue value)
    {
        if (old is not { } existing)
        {
            return null;
        }

        if (existing.Type != value.Type)
        {
            throw FakeError.Validation(IncorrectType);
        }

        var taken = AttributeSets.Elements(value).ToList();
        var left = AttributeSets.Elements(existing).Where(element => !taken.Any(gone => AttributeComparer.AreEqual(gone, element))).ToList();
        return left.Count == 0 ? (AttributeValue?)null : AttributeSets.Create(value.Type, left);
    }

    // Changes the value at the path, which the change gets as it is (null where there is none) and gives back as it shall be (null to remove it). Returns the path the change
    // took, which differs from the given one for an element appended past the end of a list, and is shorter for a change that did nothing there.
    private static List<PathSegment> Modify(Item image, DocumentPath path, Func<AttributeValue?, AttributeValue?> change)
    {
        var effective = new List<PathSegment> { path.Segments[0] };
        var existing = image.TryGetValue(path.Root, out var found) ? found : (AttributeValue?)null;
        var result = path.Segments.Count == 1 ? change(existing) : Modify(existing ?? throw InvalidPath(), path.Segments, 1, change, effective);
        if (result is { } value)
        {
            image[path.Root] = value;
        }
        else
        {
            image.Remove(path.Root);
        }

        return effective;
    }

    private static AttributeValue Modify(AttributeValue container, IReadOnlyList<PathSegment> segments, int position, Func<AttributeValue?, AttributeValue?> change, List<PathSegment> effective)
    {
        var segment = segments[position];
        var last = position == segments.Count - 1;
        if (segment.Name is { } name)
        {
            if (container.Type != AttributeType.Map)
            {
                throw InvalidPath();
            }

            effective.Add(segment);
            var map = new Item(container.AsMap());
            var child = map.TryGetValue(name, out var found) ? found : (AttributeValue?)null;
            var result = last ? change(child) : Modify(child ?? throw InvalidPath(), segments, position + 1, change, effective);
            if (result is { } value)
            {
                map[name] = value;
            }
            else
            {
                map.Remove(name);
            }

            return AttributeValue.FromMap(map);
        }

        if (container.Type != AttributeType.List)
        {
            throw InvalidPath();
        }

        var list = container.AsList().ToList();
        if (segment.Index < list.Count)
        {
            effective.Add(segment);
            var result = last ? change(list[segment.Index]) : Modify(list[segment.Index], segments, position + 1, change, effective);
            if (result is { } value)
            {
                list[segment.Index] = value;
            }
            else
            {
                list.RemoveAt(segment.Index);
            }
        }
        else if (!last)
        {
            throw InvalidPath();
        }
        else if (change(null) is { } appended)
        {
            effective.Add(PathSegment.At(list.Count));
            list.Add(appended);
        }

        return AttributeValue.FromList(list);
    }

    // A REMOVE of an index the list did not have before the update does nothing, also where a SET of the same update appended up to it (DynamoDB Local).
    private static bool IsPastTheEndBefore(DocumentPath path, Item original) =>
        path.Segments[^1].IsIndex
        && new DocumentPath([.. path.Segments.SkipLast(1)]).TryResolve(original, out var list)
        && list.Type == AttributeType.List
        && path.Segments[^1].Index >= list.AsList().Count;

    // An element removed from a list moves the ones behind it down, so an updated path through one of them names the index it has in the new item.
    private static void ShiftAfterRemoval(List<DocumentPath> updated, DocumentPath removed)
    {
        var last = removed.Segments.Count - 1;
        if (!removed.Segments[last].IsIndex)
        {
            return;
        }

        for (var i = 0; i < updated.Count; i++)
        {
            var segments = updated[i].Segments;
            if (segments.Count > last
                && segments[last].IsIndex
                && segments[last].Index > removed.Segments[last].Index
                && segments.Take(last).SequenceEqual(removed.Segments.Take(last)))
            {
                updated[i] = new DocumentPath([.. segments.Take(last), PathSegment.At(segments[last].Index - 1), .. segments.Skip(last + 1)]);
            }
        }
    }

    private static FakeError InvalidPath() => FakeError.Validation("The document path provided in the update expression is invalid for update");

    // Orders paths step by step, an index by its number, so that the removals of one list run from its highest index down.
    private sealed class PathOrder : IComparer<DocumentPath>
    {
        public static readonly PathOrder Instance = new();

        public int Compare(DocumentPath? x, DocumentPath? y)
        {
            var common = Math.Min(x!.Segments.Count, y!.Segments.Count);
            for (var i = 0; i < common; i++)
            {
                var one = x.Segments[i];
                var two = y.Segments[i];
                var order = one.IsIndex && two.IsIndex ? one.Index.CompareTo(two.Index) : string.CompareOrdinal(one.Name, two.Name);
                if (order != 0)
                {
                    return order;
                }
            }

            return x.Segments.Count.CompareTo(y.Segments.Count);
        }
    }
}
