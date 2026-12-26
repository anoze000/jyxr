using System.Text.Json;
using Game.Application.Mods;
using Game.Core.Persistence;
using Game.Core.Serialization;

namespace Game.Application;

// Both destinations are derived locally. Once the journal is durable it owns the
// outcome, even if the process exits between the two file replacements.
public static class PaymentJournal
{
    private sealed record Pair(string Auto, GameProfileRecord Profile);
    private static string Journal(string profile) => profile + ".payment";

    public static void Write(ModStoragePaths paths, string auto, GameProfileRecord profile)
    {
        Recover(paths);
        var entry = new Pair(auto, profile);
        Verify(entry);
        CheckPriorReceipts(paths.ProfilePath, profile);
        AtomicTextFile.Write(Journal(paths.ProfilePath),JsonSerializer.Serialize(entry,GameJson.Default));
        try { Apply(paths.ProfilePath,entry); }
        catch (IOException) { } // Durable commit; retry before the next save or at bootstrap.
        catch (UnauthorizedAccessException) { }
    }

    public static void Recover(ModStoragePaths paths) => RecoverProfile(paths.ProfilePath);

    public static void RecoverProfile(string profile)
    {
        var path = Journal(profile);
        if (!File.Exists(path)) return;
        var entry = JsonSerializer.Deserialize<Pair>(File.ReadAllText(path),GameJson.Default)
            ?? throw new InvalidDataException("付款恢复记录为空。");
        Verify(entry);
        CheckPriorReceipts(profile, entry.Profile);
        Apply(profile, entry);
    }

    // Never let a stale session erase receipts from a more recent profile.
    public static void CheckPriorReceipts(string path, GameProfileRecord next)
    {
        if (!File.Exists(path)) return;
        var previous = JsonSerializer.Deserialize<GameProfileRecord>(File.ReadAllText(path), GameJson.Default)
            ?? throw new InvalidDataException("付款前无法确认原档案。");
        if (previous.Version is < 1 or > GameProfileRecord.CurrentVersion ||
            previous.Payments?.Any(p => next.Payments?.GetValueOrDefault(p.Key) != p.Value) == true)
            throw new InvalidDataException("档案付款凭据已更新，请重新读取档案。");
        if (previous.Rewards != null)
            previous.Restore().Rewards.RequireSubsetOf(next.Restore().Rewards);
    }

    private static void Verify(Pair entry)
    {
        using var document = JsonDocument.Parse(entry.Auto);
        if (entry.Profile?.Version != GameProfileRecord.CurrentVersion ||
            !document.RootElement.TryGetProperty("SaveGame",out var save))
            throw new InvalidDataException("联合恢复记录缺少存档或档案。");
        var profile = entry.Profile.Restore();
        bool payment = save.TryGetProperty("Payments", out var records);
        bool reward = save.TryGetProperty("Rewards", out var keys);
        if (!payment && !reward || payment && (entry.Profile.Payments is not { Count: > 0 } paid ||
            records.Deserialize<Dictionary<string,Guid>>(GameJson.Default) is not { Count: > 0 } local ||
            local.Any(p => p.Value == Guid.Empty || paid.GetValueOrDefault(p.Key) != p.Value)))
            throw new InvalidDataException("付款恢复记录与档案不匹配。");
        if (reward)
            profile.Rewards.Resolve(keys.Deserialize<Guid[]>(GameJson.Default) ??
                throw new InvalidDataException("缺少奖励凭据。"));
    }

    private static void Apply(string profile,Pair entry)
    {
        var auto = Path.Combine(Path.GetDirectoryName(profile)!,"saves","autosave.json");
        Replace(auto,entry.Auto);
        Replace(profile,JsonSerializer.Serialize(entry.Profile,GameJson.Default));
        File.Delete(Journal(profile));
    }

    private static void Replace(string path,string json)
    {
        if (!File.Exists(path) || File.ReadAllText(path) != json)
            AtomicTextFile.Write(path,json,path + ".bak");
    }
}
