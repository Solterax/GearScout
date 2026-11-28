using System.Diagnostics;
using System.Text.RegularExpressions;
using Dalamud.Plugin.Services;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace GearScout;

internal sealed class PermanentItemCatalog(IDataManager? data, Lumina.GameData? gameData = null) : IDisposable
{
    private ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T> =>
        (data != null ? data.GetExcelSheet<T>(Dalamud.Game.ClientLanguage.English) : gameData!.GetExcelSheet<T>())
            ?? throw new InvalidOperationException($"Missing {typeof(T).Name} sheet.");
    private static readonly string[] RelicPrefixes = ["Skysteel ", "Dragonsung ", "Skysung ", "Skybuilders' ", "Splendorous ", "Crystalline ",
        "Chora-Zoi's ", "Resplendent ", "Unfinished ", "Anemos ", "Elemental ", "Bozjan ", "Law's Order ", "Blade's "];
    private IEnumerator<Item>? rows;
    private IEnumerator<SpecialShop>? shops;
    private bool itemsFinished;
    private readonly HashSet<uint> equipment = [];
    private readonly Dictionary<uint, uint> upgradeRoots = [];
    private readonly HashSet<string> anemosBases = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(uint Id, string Name)> anemosCandidates = [];
    private readonly HashSet<uint> permanent = [];
    private readonly HashSet<string> relicNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(uint Id, string Name)> replicas = [];
    public bool Ready { get; private set; }
    public string? Error { get; private set; }
    public void Update()
    {
        if (Ready || Error != null) return;
        try
        {
            if (itemsFinished) { ReadUpgradeShops(); return; }
            if (rows == null)
            {
                // These tables include early relic stages that use white/blue item rarity.
                foreach (var r in Sheet<Relic>()) { Add(r.ItemAtma.RowId); Add(r.ItemAnimus.RowId); }
                foreach (var r in Sheet<Relic3>()) { Add(r.ItemAnimus.RowId); Add(r.ItemNovus.RowId); }
                var fields = typeof(RelicItem).GetProperties().Where(p => p.PropertyType == typeof(RowRef<Item>)).ToArray();
                foreach (var r in Sheet<RelicItem>())
                    foreach (var field in fields) Add(((RowRef<Item>)field.GetValue(r)!).RowId);
                foreach (var r in Sheet<AnimaWeaponItem>()) foreach (var item in r.Item) Add(item.RowId);
                foreach (var r in Sheet<MandervilleWeaponEnhance>()) Add(r.UpgradeItem.RowId);
                rows = Sheet<Item>().GetEnumerator();
            }
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed.TotalMilliseconds < 0.5)
            {
                if (!rows.MoveNext())
                {
                    rows.Dispose(); rows = null; itemsFinished = true;
                    shops = Sheet<SpecialShop>().GetEnumerator(); return;
                }
                var r = rows.Current;
                var name = r.Name.ToString();
                if (name.StartsWith("Ultimate ", StringComparison.OrdinalIgnoreCase) ||
                    r.RowId is 21197 or 23175 or 28633 or 36810 or 38951 or 44743) permanent.Add(r.RowId);
                if (r.EquipSlotCategory.RowId == 0) continue;
                equipment.Add(r.RowId);
                if (name.StartsWith("Anemos ", StringComparison.OrdinalIgnoreCase)) anemosBases.Add(name[7..]);
                if (r.Rarity == 3 && r.LevelEquip == 70) anemosCandidates.Add((r.RowId, name));
                if (r.Rarity == 4 || IsRelicEquipmentName(name)) permanent.Add(r.RowId);
                if (permanent.Contains(r.RowId)) relicNames.Add(name);
                if (name.Contains("Replica", StringComparison.OrdinalIgnoreCase)) replicas.Add((r.RowId, name));
            }
        }
        catch (Exception ex) { Error = ex.Message; rows?.Dispose(); rows = null; }
    }
    private uint Root(uint id)
    {
        var root = id;
        while (upgradeRoots.TryGetValue(root, out var parent) && parent != root) root = parent;
        while (upgradeRoots.TryGetValue(id, out var parent) && parent != root)
        { upgradeRoots[id] = root; id = parent; }
        return root;
    }
    private void ReadUpgradeShops()
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed.TotalMilliseconds < 0.5)
        {
            if (!shops!.MoveNext())
            {
                foreach (var candidate in anemosCandidates)
                {
                    var name = candidate.Name;
                    if (name.EndsWith(" +1", StringComparison.Ordinal) || name.EndsWith(" +2", StringComparison.Ordinal)) name = name[..^3];
                    if (anemosBases.Contains(name)) permanent.Add(candidate.Id);
                }
                // Follow actual equipment-for-equipment upgrade chains in both directions.
                // This also covers early Eureka armor/tool stages without relic rarity.
                var protectedRoots = permanent.Select(Root).ToHashSet();
                foreach (var id in upgradeRoots.Keys.ToArray()) if (protectedRoots.Contains(Root(id))) permanent.Add(id);
                var itemSheet = Sheet<Item>();
                foreach (var id in permanent)
                    if (equipment.Contains(id) && itemSheet.TryGetRow(id, out var item)) relicNames.Add(item.Name.ToString());
                foreach (var replica in replicas)
                {
                    var original = Regex.Replace(replica.Name.Replace("Replica", "", StringComparison.OrdinalIgnoreCase), @"\s+", " ").Trim();
                    if (relicNames.Contains(original)) permanent.Add(replica.Id);
                }
                replicas.Clear(); relicNames.Clear(); equipment.Clear(); upgradeRoots.Clear(); anemosBases.Clear(); anemosCandidates.Clear();
                shops.Dispose(); shops = null; Ready = true; return;
            }
            foreach (var entry in shops.Current.Item)
            {
                var costs = entry.ItemCosts.Where(c => c.CurrencyCost > 0 && equipment.Contains(c.ItemCost.RowId)).Select(c => c.ItemCost.RowId).ToArray();
                if (costs.Length == 0) continue;
                var receives = entry.ReceiveItems.Where(r => r.ReceiveCount > 0 && equipment.Contains(r.Item.RowId)).Select(r => r.Item.RowId).ToArray();
                if (receives.Length == 0) continue;
                foreach (var cost in costs) foreach (var receive in receives)
                {
                    var a = Root(cost); var b = Root(receive);
                    upgradeRoots.TryAdd(a, a); upgradeRoots.TryAdd(b, b);
                    if (a != b) upgradeRoots[b] = a;
                }
            }
        }
    }
    private void Add(uint id) { if (id != 0) permanent.Add(id); }
    private static bool IsRelicEquipmentName(string name)
    {
        if (name.StartsWith("Augmented ", StringComparison.OrdinalIgnoreCase)) name = name[10..];
        return name.EndsWith(" Anemos", StringComparison.OrdinalIgnoreCase) ||
            RelicPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }
    public bool? IsPermanent(uint id) => !Ready || !Sheet<Item>().TryGetRow(id, out _) ? null : permanent.Contains(id);
    public void Dispose() { rows?.Dispose(); shops?.Dispose(); }
}
