using System.Collections.Frozen;

namespace Game.Core.Definitions;

public sealed record EncounterCandidate(string Id, int Weight, string? When = null,
    int CooldownSlots = 0, int? Limit = null, bool NoRepeat = false);

public sealed record EncounterPool(string Key, string Fallback, IReadOnlyList<EncounterCandidate> Candidates);

public sealed class EncounterCatalog(IEnumerable<EncounterPool> pools, IEnumerable<string> owners)
{
    public static EncounterCatalog Empty { get; } = new([], []);
    public IReadOnlyDictionary<string, EncounterPool> Entries { get; } =
        pools.ToFrozenDictionary(p => p.Key, StringComparer.Ordinal);
    public IReadOnlySet<string> ActivePackages { get; } = owners.ToFrozenSet(StringComparer.Ordinal);

    public static bool ValidKey(string? key) => !string.IsNullOrEmpty(key) && key.Length <= 128 &&
        key.Split('.').All(p => p.Length != 0 && p.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'));
}
