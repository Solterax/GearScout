using GearScout;
using System.Text.Json;

internal static class ProtectionSyncChecks
{
    public static void Run(Action<bool, string> check)
    {
        var gear = new TrackedSet { Job = "BRD", Pieces = [new() { ItemId = 10, Materia = [20, 20] }] };
        var other = new TrackedSet { Job = "WAR", Pieces = [new() { ItemId = 10, Materia = [21] }] };
        var glam = new TrackedSet { IsGlam = true, Pieces = [new() { ItemId = 30 }] };
        List<uint> manual = [99, 10]; List<uint> custom = [];
        List<ProtectionList> lists = [new("default", manual), new("custom", custom)];
        var managed = new Dictionary<string, HashSet<uint>>(); HashSet<uint> pinned = [];
        bool? Permanent(uint id) => id == 40 || id == 41 ? true : id == 50 ? null : false;
        ProtectionSyncPlan Plan(params TrackedSet[] sets) => ProtectionSyncRules.Plan(sets, lists, managed, pinned, Permanent);
        void Apply(ProtectionSyncPlan plan)
        {
            foreach (var c in plan.Changes)
            {
                foreach (var id in c.Add) c.List.Items.Add(id);
                foreach (var id in c.Remove) while (c.List.Items.Remove(id)) { }
            }
            managed = plan.Managed; pinned = plan.Permanent;
        }
        Apply(Plan(gear, other, glam));
        check(manual.ToHashSet().SetEquals([99, 10, 20, 21, 30]) && custom.ToHashSet().SetEquals([10, 20, 21, 30]),
            "Every job and glam set's gear and materia are protected in default and custom plans");
        check(!managed["default"].Contains(10) && !managed["default"].Contains(99) && managed["custom"].Contains(10),
            "Only newly added protections are claimed, independently for each plan");
        check(Plan(gear, other, glam).Changes.All(c => c.Add.Count == 0 && c.Remove.Count == 0), "Unchanged protection sync is idempotent");
        Apply(Plan(other, glam));
        check(manual.Contains(10) && custom.Contains(10) && !manual.Contains(20) && manual.Contains(21),
            "Deleting one set removes its unused materia but keeps gear referenced by another set");
        Apply(Plan());
        check(manual.SequenceEqual(new uint[] { 99, 10 }) && custom.Count == 0, "Deleting all sets removes managed ordinary items while preserving manual entries");
        var rare = new TrackedSet { Pieces = [new() { ItemId = 40 }, new() { ItemId = 41 }] };
        Apply(Plan(rare)); Apply(Plan());
        check(manual.Contains(40) && manual.Contains(41) && custom.Contains(40) && pinned.SetEquals([40, 41]),
            "Relic and ultimate items stay permanently protected after their last set is deleted");
        manual.Remove(40); custom.Remove(41);
        Apply(Plan());
        check(manual.Contains(40) && custom.Contains(41), "Permanently pinned items are restored when a protection list loses them");
        var unknown = new TrackedSet { Pieces = [new() { ItemId = 50 }] };
        Apply(Plan(unknown)); Apply(Plan());
        check(manual.Contains(50) && managed["default"].Contains(50), "Unknown item metadata cannot authorize removal of protection");
        var restored = JsonSerializer.Deserialize<Dictionary<string, HashSet<uint>>>(JsonSerializer.Serialize(managed))!;
        var restoredPins = JsonSerializer.Deserialize<HashSet<uint>>(JsonSerializer.Serialize(pinned))!;
        var afterRestart = ProtectionSyncRules.Plan([], lists, restored, restoredPins, Permanent);
        check(afterRestart.Permanent.SetEquals(pinned) && afterRestart.Changes.All(c => !c.Remove.Contains(40u) && !c.Remove.Contains(41u)),
            "Management provenance and permanent pins survive local serialization and restart");
        lists.Add(new("newPlan", new List<uint>()));
        Apply(Plan());
        check(lists[2].Items.Contains(40) && lists[2].Items.Contains(41), "New AutoRetainer plans receive existing permanent pins");
        var hq = new TrackedSet { Pieces = [new() { ItemId = 1_000_060, Materia = [0, 70] }] };
        Apply(Plan(hq));
        check(manual.Contains(60) && manual.Contains(70) && !manual.Contains(1_000_060) && !manual.Contains(0),
            "Protection sync normalizes HQ IDs and excludes zero placeholders");
        manual.Remove(60); Apply(Plan(hq));
        check(manual.Contains(60), "Current targets are restored after a manual protection-list change");
        manual.Add(60); Apply(Plan());
        check(!manual.Contains(60), "Deleting a managed target removes all duplicate protection entries");
        var stale = new Dictionary<string, HashSet<uint>> { ["default"] = [40] };
        var upgraded = ProtectionSyncRules.Plan([], lists, stale, [], Permanent);
        check(upgraded.Permanent.Contains(40) && upgraded.Changes.All(c => !c.Remove.Contains(40u)),
            "Previously managed relics are classified before deletion even without an existing permanent pin");
        var conflictRejected = false;
        try { ProtectionSyncRules.Plan([], [new("same", []), new("same", [])], managed, pinned, Permanent); }
        catch (ArgumentException) { conflictRejected = true; }
        check(conflictRejected, "Ambiguous plan identities fail before any protection mutation");
        var away = ProtectionSyncRules.Plan([], [new("different-profile:default", new List<uint> { 60 })],
            new Dictionary<string, HashSet<uint>> { ["original-profile:default"] = [60] }, [], Permanent);
        check(away.Changes[0].Remove.Count == 0 && away.Managed.ContainsKey("original-profile:default"),
            "Another configuration profile retains manual protections and preserves the original profile's management history");
    }
}
