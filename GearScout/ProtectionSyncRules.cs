namespace GearScout;

public sealed record ProtectionList(string Key, ICollection<uint> Items);
public sealed record ProtectionChange(ProtectionList List, IReadOnlyList<uint> Add, IReadOnlyList<uint> Remove);
public sealed record ProtectionSyncPlan(IReadOnlyList<ProtectionChange> Changes,
    Dictionary<string, HashSet<uint>> Managed, HashSet<uint> Permanent);

public static class ProtectionSyncRules
{
    public static ProtectionSyncPlan Plan(IEnumerable<TrackedSet> sets, IReadOnlyList<ProtectionList> lists,
        IReadOnlyDictionary<string, HashSet<uint>> managed, IEnumerable<uint> permanent, Func<uint, bool?> isPermanent)
    {
        if (lists.Select(l => l.Key).Distinct().Count() != lists.Count) throw new ArgumentException("Duplicate protection plan identifiers.");
        var wanted = sets.SelectMany(s => s.Pieces).SelectMany(p => new[] { p.ItemId }.Concat(p.Materia ?? []))
            .Select(LootMatcher.BaseItemId).Where(id => id != 0).ToHashSet();
        var pinned = permanent.Select(LootMatcher.BaseItemId).Where(id => id != 0).ToHashSet();
        var classifications = new Dictionary<uint, bool?>();
        foreach (var id in wanted.Concat(managed.Values.SelectMany(v => v)).Distinct())
        {
            var classification = isPermanent(id); classifications[id] = classification;
            if (classification == true) pinned.Add(id);
        }
        wanted.UnionWith(pinned);
        // Keep provenance for temporarily absent plans/configuration profiles too.
        var nextManaged = managed.ToDictionary(p => p.Key, p => p.Value.ToHashSet());
        var changes = new List<ProtectionChange>();
        foreach (var list in lists)
        {
            var current = list.Items.ToHashSet();
            var previous = managed.TryGetValue(list.Key, out var tracked) ? tracked : [];
            var add = wanted.Except(current).Order().ToArray();
            // Unknown item metadata is never permission to remove protection.
            var remove = previous.Where(id => !wanted.Contains(id) && classifications.GetValueOrDefault(id) == false).Order().ToArray();
            var next = previous.Except(remove).ToHashSet();
            next.UnionWith(add);
            nextManaged[list.Key] = next;
            changes.Add(new(list, add, remove));
        }
        return new(changes, nextManaged, pinned);
    }
}
