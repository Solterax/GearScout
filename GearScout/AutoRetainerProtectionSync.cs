namespace GearScout;

internal sealed class AutoRetainerProtectionSync(Plugin plugin) : IDisposable
{
    private readonly PermanentItemCatalog catalog = new(Plugin.Data);
    private long nextSync;
    private bool savePending;
    private string? lastError;
    public string Status { get; private set; } = "Waiting for AutoRetainer.";
    public void Request() => nextSync = 0;

    public void Update()
    {
        if (!plugin.Config.SyncAutoRetainerProtection) { Status = "Paused. Existing protections are retained."; return; }
        if (!catalog.Ready && catalog.Error == null && Plugin.PluginInterface.InstalledPlugins.Any(p => p.InternalName == "AutoRetainer" && p.IsLoaded))
        { catalog.Update(); if (catalog.Ready) nextSync = 0; }
        if (Environment.TickCount64 < nextSync) return;
        nextSync = Environment.TickCount64 + 5000;
        if (!Plugin.PluginInterface.InstalledPlugins.Any(p => p.InternalName == "AutoRetainer" && p.IsLoaded))
        { Status = "Waiting for AutoRetainer to load. Saved sets will sync automatically."; return; }
        try
        {
            var access = AutoRetainerProtectionAccess.Connect();
            var plan = ProtectionSyncRules.Plan(plugin.Config.Sets, access.Lists, plugin.Config.AutoRetainerManagedProtection,
                plugin.Config.AutoRetainerPermanentProtection, catalog.IsPermanent);
            var changed = plan.Changes.Any(c => c.Add.Count > 0 || c.Remove.Any(c.List.Items.Contains));
            var trackingChanged = !plan.Permanent.SetEquals(plugin.Config.AutoRetainerPermanentProtection) ||
                plan.Managed.Count != plugin.Config.AutoRetainerManagedProtection.Count || plan.Managed.Any(p =>
                    !plugin.Config.AutoRetainerManagedProtection.TryGetValue(p.Key, out var old) || !old.SetEquals(p.Value));
            // Retain this provenance in memory even if either save fails; retry persistence.
            // If the process exits first, untracked additions are conservatively left protected.
            savePending |= changed || trackingChanged;
            plugin.Config.AutoRetainerManagedProtection = plan.Managed;
            plugin.Config.AutoRetainerPermanentProtection = plan.Permanent;
            foreach (var change in plan.Changes)
            {
                foreach (var id in change.Add) if (!change.List.Items.Contains(id)) change.List.Items.Add(id);
                foreach (var id in change.Remove) while (change.List.Items.Remove(id)) { }
            }
            if (savePending)
            {
                access.SaveAndVerify();
                plugin.SaveProtectionState();
                savePending = false;
            }
            Status = $"Synced {plugin.Config.Sets.SelectMany(s => s.Pieces).Select(p => p.ItemId).Distinct().Count()} gear targets and their materia to {access.Lists.Count} AutoRetainer plan(s). {plan.Permanent.Count} permanently pinned items.";
            if (!catalog.Ready) Status += catalog.Error == null ? " Deletions paused while relic/ultimate rules load." : " Deletions paused: " + catalog.Error;
            lastError = null;
        }
        catch (Exception ex)
        {
            Status = "Protection sync pending: " + (ex.InnerException?.Message ?? ex.Message);
            if (lastError != Status) { Plugin.Log.Warning(ex, "AutoRetainer protection sync could not finish; retrying"); lastError = Status; }
        }
    }
    public void Dispose() => catalog.Dispose();
}
