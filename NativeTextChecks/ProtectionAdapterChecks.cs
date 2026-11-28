using GearScout;
using Newtonsoft.Json;

internal static class ProtectionAdapterChecks
{
    public static void Run()
    {
        var config = new TestConfig();
        config.DefaultIMSettings.IMProtectList.Add(10);
        config.AdditionalIMSettings.Add(new() { GUID = "second", IMProtectList = [20] });
        var lists = AutoRetainerProtectionAccess.BindLists(config);
        if (lists.Count != 2 || lists[0].Key != "default" || lists[1].Key != "plan:second") throw new Exception("Protection-plan identity binding failed.");
        lists[1].Items.Add(30);
        if (!config.AdditionalIMSettings[0].IMProtectList.Contains(30)) throw new Exception("Protection binding did not use the live list.");
        TestSaver.DefaultConfigurationFileName = Path.Combine(Path.GetTempPath(), "GearScout-protection-check-" + Guid.NewGuid() + ".json");
        try
        {
            var access = new AutoRetainerProtectionAccess(config, lists, typeof(TestSaver));
            access.SaveAndVerify();
            new AutoRetainerProtectionAccess(config, lists.Select(l => new ProtectionList("profile:" + l.Key, l.Items)).ToArray(),
                typeof(TestSaver), "profile:").SaveAndVerify();
            TestSaver.FailSave = true;
            lists[0].Items.Add(40);
            var rejected = false;
            try { access.SaveAndVerify(); } catch (IOException) { rejected = true; }
            if (!rejected) throw new Exception("Silently failed AutoRetainer saves must be detected.");
        }
        finally { TestSaver.FailSave = false; File.Delete(TestSaver.DefaultConfigurationFileName); }
        config.AdditionalIMSettings.Add(new() { GUID = "second" });
        var duplicateRejected = false;
        try { AutoRetainerProtectionAccess.BindLists(config); } catch (InvalidOperationException) { duplicateRejected = true; }
        if (!duplicateRejected) throw new Exception("Duplicate custom plan identities must be rejected.");
        var unsupportedRejected = false;
        try { AutoRetainerProtectionAccess.BindLists(new object()); } catch (InvalidOperationException) { unsupportedRejected = true; }
        if (!unsupportedRejected) throw new Exception("Unsupported AutoRetainer configuration must be rejected.");
        Console.WriteLine("7 AutoRetainer adapter checks passed: plan identities, live-list binding, verified persistence, configuration scopes, failed-save detection, duplicate identities and unsupported layouts.");
    }
    private sealed class TestPlan { public string GUID = ""; public List<uint> IMProtectList = []; }
    private sealed class TestConfig { public TestPlan DefaultIMSettings = new(); public List<TestPlan> AdditionalIMSettings = []; }
    private static class TestSaver
    {
        public static string DefaultConfigurationFileName { get; set; } = "";
        public static bool FailSave;
        public static void SaveConfiguration(object config, string path, bool pretty, bool append, object? factory, bool? async, bool? reliable)
        { if (!FailSave) File.WriteAllText(path, JsonConvert.SerializeObject(config)); }
    }
    public static void CheckGame(Lumina.GameData game)
    {
        using var catalog = new PermanentItemCatalog(null, game);
        while (!catalog.Ready && catalog.Error == null) catalog.Update();
        if (catalog.Error != null) throw new Exception(catalog.Error);
        uint[] protectedIds = [1955, 6261, 51004, 51784, 20963, 39168, 44743, 13597, 13611, 12116, 13776, 29612, 24759];
        foreach (var id in protectedIds)
            if (catalog.IsPermanent(id) != true) throw new Exception($"Relic/ultimate classification failed for item {id}.");
        foreach (var name in new[] { "Myochin Jingasa +1", "Myochin Jingasa +2" })
        {
            var row = game.GetExcelSheet<Lumina.Excel.Sheets.Item>()!.First(i => i.Name.ToString() == name);
            if (catalog.IsPermanent(row.RowId) != true) throw new Exception($"Relic upgrade-chain classification failed for {name}.");
        }
        // Ordinary raid equipment, a non-relic replica and materia must remain removable.
        foreach (var id in new uint[] { 9004, 13794, 41772 })
            if (catalog.IsPermanent(id) != false) throw new Exception($"Ordinary item {id} was incorrectly pinned.");
        if (catalog.IsPermanent(uint.MaxValue) != null) throw new Exception("Unknown item metadata must fail closed.");
        Console.WriteLine("19 installed-game protection checks passed: relic weapons/tools, early stages, replicas, ultimate gear/totem, relic armor upgrade chains, ordinary items and unknown IDs.");
    }
}
