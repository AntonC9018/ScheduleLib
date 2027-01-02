using System.Collections.Frozen;
using System.Collections.Immutable;

namespace ScheduleService.Timetables;

/// <summary>
/// Finds items by their name in the spelling of a request. Different names can differ only in what
/// <see cref="LookupKey"/> leaves out, so the exact name wins over the others.
/// </summary>
internal sealed class NameIndex<T>
{
    private readonly FrozenDictionary<string, T> _byName;
    private readonly ILookup<string, T> _byKey;

    /// <param name="items">Items with different names.</param>
    /// <param name="nameOf">The name of an item.</param>
    public NameIndex(IReadOnlyCollection<T> items, Func<T, string> nameOf)
    {
        _byName = items.ToFrozenDictionary(
            keySelector: nameOf,
            elementSelector: item => item);
        _byKey = items.ToLookup(
            keySelector: item => LookupKey.Of(nameOf(item)),
            elementSelector: item => item);
    }

    /// <returns>Several items when the name fits all of them equally.</returns>
    public ImmutableArray<T> Find(string name)
    {
        if (_byName.TryGetValue(name, out var item))
        {
            return [item];
        }
        return [.. _byKey[LookupKey.Of(name)]];
    }
}
