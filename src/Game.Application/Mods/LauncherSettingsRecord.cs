using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Serialization;

namespace Game.Application.Mods;

public sealed record LauncherSettingsRecord(
    int Version,
    string? PrimaryModId,
    IReadOnlyList<string> EnabledAddonIds)
{
    // Existing v3 files contain only the most recently used game and its order.
    public IReadOnlyDictionary<string, string[]>? GameOrders { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LauncherLanguages? Languages { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemePreferences? Themes { get; init; }

    public LauncherSettingsRecord WithLoadout(ModLoadout loadout)
    {
        var orders = GetOrders();
        var ids = loadout.AddonMods.Select(m => m.ModId).ToArray();
        orders[loadout.PrimaryMod.ModId] = ids;
        return this with { PrimaryModId = loadout.PrimaryMod.ModId, EnabledAddonIds = ids, GameOrders = orders };
    }

    public Dictionary<string, string[]> GetOrders()
    {
        var orders = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (id, order) in GameOrders ?? new Dictionary<string, string[]>())
            if (order is not null) orders[id] = order;
        if (!string.IsNullOrEmpty(PrimaryModId)) orders[PrimaryModId] = EnabledAddonIds.ToArray();
        return orders;
    }

    public const int CurrentVersion = 3;

    public static LauncherSettingsRecord Empty => new(CurrentVersion, null, []);
}

public sealed class LauncherSettingsStore
{
    private readonly string _settingsPath;

    public LauncherSettingsStore(string settingsPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsPath);
        _settingsPath = settingsPath;
    }

    public LauncherSettingsRecord LoadOrEmpty()
    {
        try { return LoadForUpdate(); }
        catch { return LauncherSettingsRecord.Empty; }
    }

    // Never replace an unreadable order or the preferences of other games.
    public LauncherSettingsRecord LoadForUpdate()
    {
        if (!File.Exists(_settingsPath))
        {
            return LauncherSettingsRecord.Empty;
        }

        var json = File.ReadAllText(_settingsPath);
        var settings = JsonSerializer.Deserialize<LauncherSettingsRecord>(json, GameJson.Default);
        return settings is { Version: LauncherSettingsRecord.CurrentVersion, EnabledAddonIds: not null }
            ? settings : throw new InvalidDataException("启动器设置无效。");
    }

    public void Save(LauncherSettingsRecord settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var directoryPath = Path.GetDirectoryName(_settingsPath);
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            throw new InvalidOperationException($"Invalid launcher settings path: {_settingsPath}");
        }

        Directory.CreateDirectory(directoryPath);
        var json = JsonSerializer.Serialize(settings, GameJson.Default);
		AtomicTextFile.Write(_settingsPath, json);
    }
}
