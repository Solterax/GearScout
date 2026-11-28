using System.Collections;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

namespace GearScout;

// AutoRetainer currently has read-only protection IPC. Bind its live config rather than
// editing DefaultConfig.json behind the running plugin. Reject unfamiliar layouts.
internal sealed class AutoRetainerProtectionAccess(object config, IReadOnlyList<ProtectionList> lists, Type ezConfig, string scope = "")
{
    public IReadOnlyList<ProtectionList> Lists { get; } = lists;
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static object? Member(object value, string name) => value.GetType().GetField(name, Flags)?.GetValue(value) ??
        value.GetType().GetProperty(name, Flags)?.GetValue(value);

    internal static IReadOnlyList<ProtectionList> BindLists(object config)
    {
        var lists = new List<ProtectionList>();
        void Add(object plan, string key)
        {
            if (string.IsNullOrEmpty(key) || Member(plan, "IMProtectList") is not ICollection<uint> items || items.IsReadOnly)
                throw new InvalidOperationException("Unsupported AutoRetainer protection-list layout.");
            lists.Add(new(key, items));
        }
        Add(Member(config, "DefaultIMSettings") ?? throw new InvalidOperationException("AutoRetainer default plan is unavailable."), "default");
        if (Member(config, "AdditionalIMSettings") is not IEnumerable additional)
            throw new InvalidOperationException("AutoRetainer custom plans are unavailable.");
        foreach (var plan in additional)
        {
            var identity = Member(plan, "GUID")?.ToString();
            if (string.IsNullOrWhiteSpace(identity) || (Guid.TryParse(identity, out var guid) && guid == Guid.Empty))
                throw new InvalidOperationException("AutoRetainer plan has no stable identity.");
            Add(plan, "plan:" + identity);
        }
        if (lists.Select(l => l.Key).Distinct().Count() != lists.Count) throw new InvalidOperationException("Duplicate AutoRetainer plan identities.");
        return lists;
    }

    public static AutoRetainerProtectionAccess Connect()
    {
        var candidates = new List<(object Config, Type EzConfig)>();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "AutoRetainer"))
        {
            var type = assembly.GetType("AutoRetainer.AutoRetainer");
            var instance = type?.GetField("P", Flags)?.GetValue(null);
            if (instance == null || Member(instance, "ReadOnly") is not false) continue;
            var config = type?.GetProperty("C", Flags)?.GetValue(null);
            foreach (var dependency in AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "ECommons"))
            {
                var ez = dependency.GetType("ECommons.Configuration.EzConfig");
                if (config != null && ez?.GetProperty("Config", Flags)?.GetValue(null) is { } registered && ReferenceEquals(config, registered))
                    candidates.Add((config, ez));
            }
        }
        if (candidates.Count != 1) throw new InvalidOperationException("Waiting for one loaded, writable AutoRetainer instance.");
        var candidate = candidates[0];
        if (!candidate.EzConfig.GetMethods(Flags).Any(m => m.Name == "SaveConfiguration" && m.GetParameters().Length == 7) ||
            candidate.EzConfig.GetProperty("DefaultConfigurationFileName", Flags)?.GetValue(null) is not string configPath)
            throw new InvalidOperationException("AutoRetainer configuration save API changed.");
        var scope = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(configPath).ToUpperInvariant())))[..16] + ":";
        var lists = BindLists(candidate.Config).Select(l => new ProtectionList(scope + l.Key, l.Items)).ToArray();
        return new(candidate.Config, lists, candidate.EzConfig, scope);
    }

    public void SaveAndVerify()
    {
        var method = ezConfig.GetMethods(Flags).SingleOrDefault(m => m.Name == "SaveConfiguration" && m.GetParameters().Length == 7)
            ?? throw new InvalidOperationException("AutoRetainer configuration save API changed.");
        var path = ezConfig.GetProperty("DefaultConfigurationFileName", Flags)?.GetValue(null) as string
            ?? throw new InvalidOperationException("AutoRetainer configuration path is unavailable.");
        // Use AutoRetainer's own serializer and storage backend, synchronously. Its writer
        // logs I/O failures internally, so verify only the protection lists after saving.
        method.Invoke(null, [config, path, true, false, null, false, null]);
        var saved = JObject.Parse(File.ReadAllText(path));
        var disk = new Dictionary<string, HashSet<uint>>
        {
            [scope + "default"] = saved["DefaultIMSettings"]?["IMProtectList"]?.ToObject<HashSet<uint>>()
                ?? throw new InvalidOperationException("Saved AutoRetainer default protection list is unavailable."),
        };
        foreach (var plan in saved["AdditionalIMSettings"] ?? new JArray())
            disk.Add(scope + "plan:" + plan["GUID"]?.ToString(), plan["IMProtectList"]?.ToObject<HashSet<uint>>()
                ?? throw new InvalidOperationException("Saved AutoRetainer custom protection list is unavailable."));
        if (Lists.Any(l => !disk.TryGetValue(l.Key, out var items) || !items.SetEquals(l.Items)))
            throw new IOException("AutoRetainer protection changes have not been saved. GearScout will retry.");
    }
}
