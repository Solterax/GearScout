using Dalamud.Configuration;

namespace GearScout;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 3;
    public List<TrackedSet> Sets { get; set; } = [];
    public Dictionary<string, Guid> SelectedByJob { get; set; } = [];
    public bool HighlightLoot { get; set; } = true;
    public bool NotifyWantedItems { get; set; } = true;
    public bool AutoEquipOnEntry { get; set; } = true;
    public bool SyncAutoRetainerProtection { get; set; } = true;
    public Dictionary<string, HashSet<uint>> AutoRetainerManagedProtection { get; set; } = [];
    public HashSet<uint> AutoRetainerPermanentProtection { get; set; } = [];
    public List<StorageSnapshot> StorageSnapshots { get; set; } = [];
}
