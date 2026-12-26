using System.Text.Json.Serialization;
using Game.Core.Story;

namespace Game.Application.Mods;

public sealed record ModLoadout
{
    public ModLoadout(ModContext primaryMod, IReadOnlyList<ModContext> addonMods)
    {
        ArgumentNullException.ThrowIfNull(primaryMod);
        ArgumentNullException.ThrowIfNull(addonMods);
        if (primaryMod.Manifest.Type != ModType.Game)
        {
            throw new InvalidOperationException($"Primary mod '{primaryMod.ModId}' must have type 'game'.");
        }

        if (primaryMod.Manifest.SaveImpact != SaveImpact.Structural)
        {
            throw new InvalidOperationException($"Primary mod '{primaryMod.ModId}' must have structural save impact.");
        }

        if (addonMods.Any(static mod => mod.Manifest.Type != ModType.Addon))
        {
            throw new InvalidOperationException("Every non-primary mod must have type 'addon'.");
        }

        PrimaryMod = primaryMod;
        AddonMods = addonMods.ToArray();
        ModsInLoadOrder = [PrimaryMod, .. AddonMods];
        // A skin and a menu are independently replaceable; disabled addons never participate.
        var menu = ModsInLoadOrder.LastOrDefault(m => m.Manifest.TitleMenu != null || m.Manifest.TitleNavigation != null);
        TitleMenu = menu?.Manifest.TitleMenu;
        TitleNavigation = menu?.Manifest.TitleNavigation;
        TitleMenuOwner = menu?.ModId;
        var skin = ModsInLoadOrder.LastOrDefault(m => m.Manifest.TitleStyle != null);
        TitleStyle = skin?.Manifest.TitleStyle;
        if (TitleNavigation != null)
        {
            foreach (var page in TitleNavigation.Pages)
                (TitleStyle ?? new TitleStyle()).ValidateLayout(page.Buttons.Count, true, skin?.ModId ?? menu!.ModId);
        }
        else if (skin?.Manifest.TitleStyle is { } style)
            style.ValidateLayout(TitleMenu?.Count ?? 3, TitleMenu?.All(item => item.Action != "mods") ?? true, skin.ModId);
        StoragePaths = primaryMod.StoragePaths;
        Dependencies = new ModDependencies(ModsInLoadOrder);
        Capabilities = ModCapabilities.Resolve(ModsInLoadOrder, Dependencies);
    }

    public ModContext PrimaryMod { get; }
    public IReadOnlyList<ModContext> AddonMods { get; }
    public IReadOnlyList<ModContext> ModsInLoadOrder { get; }
    public TitleStyle? TitleStyle { get; }
    public TitleNavigation? TitleNavigation { get; }
    public string? TitleMenuOwner { get; }
    public IReadOnlyList<TitleMenuEntry>? TitleMenu { get; }
    public ModStoragePaths StoragePaths { get; }
    public ModCapabilities Capabilities { get; }
    private ModDependencies Dependencies { get; }

    public void ValidateStoryCommand(StorySegmentEntry entry, CommandStep command, IReadOnlyList<BranchCase> guards)
    {
        var capability = command.Call.Root.Name switch
        {
            "flow_document" or "task_wait" or "task_resume" or "task_cancel" or "flow_choose" or "flow_exchange" or "flow_change" => ModCapabilities.StoryFlow,
            "forge_equipment" => ModCapabilities.Forge,
            "train_skill" => ModCapabilities.Mastery,
            "train_growth" or "train_lightness" => ModCapabilities.Training,
            "companion_bind" or "companion_enable" or "companion_allow" => ModCapabilities.Companions,
            "buy_offer" => ModCapabilities.Payments,
            "breakthrough" or "growth_choose" => ModCapabilities.Growth,
            "award_mark" or "activate_mark" => ModCapabilities.Foundation,
            "party_relation" or "advance_to_slot" or "set_slot_deadline" => ModCapabilities.RuleContext,
            "pulse_start" or "pulse_take" or "pulse_clear" or "pulse_clear_all" => ModCapabilities.Pulse,
            "npc_remember" or "npc_forget" => ModCapabilities.NpcMemories,
            "encounter_pick" or "encounter_claim" => ModCapabilities.Encounters,
            "table_pick" or "table_exchange" => ModCapabilities.RuleTables,
            "sample_pool" => ModCapabilities.Sampling,
            "grant_equipment_skill" => ModCapabilities.SkillSources,
            "state_bool" or "state_number" or "state_text" => ModCapabilities.ScopedState,
            ModCapabilities.TransferCommand => ModCapabilities.PartyTransfer,
            ModCapabilities.AugmentCommand => ModCapabilities.EquipmentAugment,
            _ => null,
        };
        if (capability is null) return;

        var owner = ModsInLoadOrder.FirstOrDefault(mod =>
            entry.ScriptId.StartsWith(mod.ModId + "/", StringComparison.Ordinal));
        var request = owner?.Manifest.Capabilities?.FirstOrDefault(item => item.Id == capability);
        var location = $"剧情 {entry.ScriptId} 段「{entry.Id}」的 {command.Call.Root.Name}";
        if (request is null)
            throw new InvalidOperationException($"{location} 必须在所属包的 capabilities 声明 {capability}。" +
                (owner == null ? "" : Dependencies.Describe(owner)));
        if (capability == ModCapabilities.Pulse && (request.Optional ||
            command.Call.Root.Arguments.FirstOrDefault() is not LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Text } pulse ||
            pulse.Value.Text != owner!.ModId))
            throw new InvalidOperationException($"{location} 需要本包必选 {capability} 和固定包名。");
        if (request.Optional && capability is ModCapabilities.Encounters or ModCapabilities.Training)
            throw new InvalidOperationException($"{location} 需要本包必选 {capability}。");
        if (capability == ModCapabilities.NpcMemories &&
            (request.Optional || command.Call.Root.Arguments is not
                [LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Text } memory, _] ||
             !memory.Value.Text!.StartsWith(owner!.ModId + ":", StringComparison.Ordinal) ||
             !Capabilities.Memories.ContainsKey(memory.Value.Text)))
            throw new InvalidOperationException($"{location} 需要必选 {capability} 和本包声明的固定经历键。");
        if (capability == ModCapabilities.ScopedState)
        {
            if (command.Call.Root.Arguments.Count != 2 ||
                command.Call.Root.Arguments[0] is not LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Text } literal ||
                literal.Value.AsString("key") is not { } key ||
                !key.StartsWith(owner!.ModId + ":", StringComparison.Ordinal) ||
                !Capabilities.States.TryGetValue(key, out var declaration) || declaration.Writer != "story" ||
                command.Call.Root.Name != "state_" + (declaration.Type == "int" ? "number" : declaration.Type))
                throw new InvalidOperationException($"{location} 只能写入本包声明并允许剧情写入的字面量键。");
        }
        if (request.Optional && !guards.Any(guard => GuardsCapability(guard, request)))
            throw new InvalidOperationException(
                $"{location} 为可选能力，请放入 if has_capability('{capability}', '{request.MinVersion}') 分支。");
    }

    private static bool GuardsCapability(BranchCase branch, ModCapabilityRequest request)
    {
        if (branch.When.Root is not CallExpressionSyntax { Name: "has_capability" } call) return false;
        var args = call.Arguments;
        return args.Count is 1 or 2 &&
            args[0] is LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Text } id &&
            id.Value.AsString("id") == request.Id &&
            (args.Count == 1 ? request.MinVersion == "1.0" :
                args[1] is LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Text } version &&
                version.Value.AsString("minVersion") == request.MinVersion);
    }

    public void ValidateClientVersion(string clientVersion)
    {
        foreach (var mod in ModsInLoadOrder)
        {
            if (mod.Manifest.MinClientVersion is not { } minimum) continue;
            if (!TryParseVersion(minimum, out var required))
                throw new InvalidOperationException($"{Dependencies.Describe(mod)} 的 minClientVersion 无效：{minimum}。");
            if (!TryParseVersion(clientVersion, out var current) || current < required)
                throw ModDiagnostic.Attach(new InvalidOperationException($"{Dependencies.Describe(mod)} minClientVersion 需要客户端 {minimum} 或更高版本，当前为 {clientVersion}。"), "client", mod.ModId, minimum, clientVersion);
        }

        // Version.CompareTo distinguishes absent components from zero. Normalize 1.1 and 1.1.0.
        static bool TryParseVersion(string value, out Version version)
        {
            version = new Version();
            if (!Version.TryParse(value, out var parsed)) return false;
            version = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build), Math.Max(0, parsed.Revision));
            return true;
        }
    }

    public IReadOnlyList<ModVersionReference> CreateVersionReferences() =>
        ModsInLoadOrder
            .Select(static mod => new ModVersionReference(
                mod.ModId,
                mod.Manifest.Version,
                mod.Manifest.SaveImpact))
            .ToArray();

    public ModLoadoutComparison Compare(IReadOnlyList<ModVersionReference>? savedMods)
    {
        var current = CreateVersionReferences();
        var saved = savedMods ?? [];
        foreach (var mod in current.Concat(saved))
        {
            ValidateVersionReference(mod);
        }

        var currentById = current.ToDictionary(static mod => mod.Id, StringComparer.Ordinal);
        var savedById = saved.ToDictionary(static mod => mod.Id, StringComparer.Ordinal);
        var differences = new List<ModLoadoutDifference>();

        foreach (var currentMod in current)
        {
            if (!savedById.TryGetValue(currentMod.Id, out var savedMod))
            {
                AddDifference(currentMod.Id, ModLoadoutDifferenceKind.Added, null, currentMod.Version, currentMod.SaveImpact);
                continue;
            }

            if (!string.Equals(savedMod.Version, currentMod.Version, StringComparison.Ordinal))
            {
                AddDifference(
                    currentMod.Id,
                    ModLoadoutDifferenceKind.VersionChanged,
                    savedMod.Version,
                    currentMod.Version,
                    Max(savedMod.SaveImpact, currentMod.SaveImpact));
            }
            else if (savedMod.SaveImpact != currentMod.SaveImpact)
            {
                AddDifference(currentMod.Id, ModLoadoutDifferenceKind.SaveImpactChanged,
                    savedMod.Version, currentMod.Version, Max(savedMod.SaveImpact, currentMod.SaveImpact));
            }
        }

        foreach (var savedMod in saved)
        {
            if (!currentById.ContainsKey(savedMod.Id))
            {
                AddDifference(savedMod.Id, ModLoadoutDifferenceKind.Removed, savedMod.Version, null, savedMod.SaveImpact);
            }
        }

        var sharedIds = saved
            .Where(mod => currentById.TryGetValue(mod.Id, out var currentMod) &&
                          Max(mod.SaveImpact, currentMod.SaveImpact) != SaveImpact.None)
            .Select(static mod => mod.Id)
            .ToArray();
        var currentOrder = current
            .Where(mod => savedById.TryGetValue(mod.Id, out var savedMod) &&
                          Max(mod.SaveImpact, savedMod.SaveImpact) != SaveImpact.None)
            .Select(static mod => mod.Id)
            .Select((id, index) => KeyValuePair.Create(id, index))
            .ToDictionary(StringComparer.Ordinal);
        var reorderedIds = new HashSet<string>(StringComparer.Ordinal);
        for (var leftIndex = 0; leftIndex < sharedIds.Length; leftIndex++)
        {
            for (var rightIndex = leftIndex + 1; rightIndex < sharedIds.Length; rightIndex++)
            {
                var leftId = sharedIds[leftIndex];
                var rightId = sharedIds[rightIndex];
                if (currentOrder[leftId] <= currentOrder[rightId])
                {
                    continue;
                }

                reorderedIds.Add(leftId);
                reorderedIds.Add(rightId);
            }
        }

        foreach (var modId in reorderedIds)
        {
            var savedMod = savedById[modId];
            var currentMod = currentById[modId];
            AddDifference(
                modId,
                ModLoadoutDifferenceKind.OrderChanged,
                savedMod.Version,
                currentMod.Version,
                Max(savedMod.SaveImpact, currentMod.SaveImpact));
        }

        var warningImpact = differences.Count == 0
            ? SaveImpact.None
            : differences.Max(static difference => difference.Impact);
        return new ModLoadoutComparison(warningImpact, differences);

        void AddDifference(
            string id,
            ModLoadoutDifferenceKind kind,
            string? savedVersion,
            string? currentVersion,
            SaveImpact impact)
        {
            if (impact != SaveImpact.None)
            {
                differences.Add(new ModLoadoutDifference(id, kind, savedVersion, currentVersion, impact));
            }
        }
    }

    private static SaveImpact Max(SaveImpact left, SaveImpact right) => left >= right ? left : right;

    private static void ValidateVersionReference(ModVersionReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentException.ThrowIfNullOrWhiteSpace(reference.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(reference.Version);
        if (!Enum.IsDefined(reference.SaveImpact))
        {
            throw new InvalidOperationException(
                $"Mod version reference '{reference.Id}' has invalid save impact '{reference.SaveImpact}'.");
        }
    }
}

public sealed record ModVersionReference(
    string Id,
    string Version,
    [property: JsonRequired] SaveImpact SaveImpact);

public enum ModLoadoutDifferenceKind
{
    Added,
    Removed,
    VersionChanged,
    OrderChanged,
    SaveImpactChanged,
}

public sealed record ModLoadoutDifference(
    string Id,
    ModLoadoutDifferenceKind Kind,
    string? SavedVersion,
    string? CurrentVersion,
    SaveImpact Impact);

public readonly record struct ModLoadoutComparison(
    SaveImpact WarningImpact,
    IReadOnlyList<ModLoadoutDifference> Differences)
{
    public bool HasWarning => WarningImpact != SaveImpact.None;
}

public sealed class ModLoadoutResolver
{
    private readonly Dictionary<string, ModContext> _mods;

    public ModLoadoutResolver(IEnumerable<ModContext> mods)
    {
        ArgumentNullException.ThrowIfNull(mods);
        var indexed = new Dictionary<string, ModContext>(StringComparer.Ordinal);
        foreach (var mod in mods)
        {
            if (!indexed.TryAdd(mod.ModId, mod))
            {
                throw ModDiagnostic.Attach(new InvalidOperationException($"Mod id '{mod.ModId}' is duplicated."), "duplicate", mod.ModId);
            }
        }

        _mods = indexed;
    }

    public ModLoadout Resolve(string primaryModId, IReadOnlyList<string> requestedAddonIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(primaryModId);
        ArgumentNullException.ThrowIfNull(requestedAddonIds);

        var primary = GetRequired(primaryModId.Trim());
        if (primary.Manifest.Type != ModType.Game)
        {
            throw new InvalidOperationException($"Selected primary mod '{primary.ModId}' must have type 'game'.");
        }

        var requestedOrder = new List<string>();
        var requestedSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var addonId in requestedAddonIds)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(addonId);
            var normalizedId = addonId.Trim();
            if (requestedSet.Add(normalizedId))
            {
                requestedOrder.Add(normalizedId);
            }
        }

        var ordered = new List<ModContext>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var visiting = new List<string>();
        foreach (var addonId in requestedOrder)
        {
            VisitAddon(addonId, primary, ordered, visited, visiting);
        }

        return new ModLoadout(primary, ordered);
    }

    public bool CanMove(IReadOnlyList<ModContext> addons, int fromIndex, int toIndex)
    {
        ArgumentNullException.ThrowIfNull(addons);
        if (fromIndex < 0 || fromIndex >= addons.Count || toIndex < 0 || toIndex >= addons.Count)
        {
            return false;
        }

        var reordered = addons.ToList();
        var moved = reordered[fromIndex];
        reordered.RemoveAt(fromIndex);
        reordered.Insert(toIndex, moved);
        var positions = reordered
            .Select((mod, index) => KeyValuePair.Create(mod.ModId, index))
            .ToDictionary(StringComparer.Ordinal);

        return reordered.All(mod => mod.Manifest.ResolvedDependencies.All(dependencyId =>
            _mods.TryGetValue(dependencyId, out var dependency) &&
            (dependency.Manifest.Type == ModType.Game ||
             positions.TryGetValue(dependencyId, out var index) && index < positions[mod.ModId])));
    }

    private void VisitAddon(
        string modId,
        ModContext primary,
        ICollection<ModContext> ordered,
        ISet<string> visited,
        List<string> visiting)
    {
        if (visited.Contains(modId))
        {
            return;
        }

        var mod = GetRequired(modId, visiting, primary.ModId);
        if (mod.Manifest.Type != ModType.Addon)
        {
            throw new InvalidOperationException(
                $"Addon dependency '{mod.ModId}' is a game mod. The selected primary mod is '{primary.ModId}'.");
        }

        if (visiting.Contains(modId))
        {
            throw ModDiagnostic.Attach(new InvalidOperationException($"Circular mod dependency detected at '{modId}'. " +
                $"主包「{primary.ModId}」；依赖链：{string.Join(" → ", visiting)} → {modId}。"), "cycle", string.Join(" → ", visiting.Append(modId)));
        }
        visiting.Add(modId);

        foreach (var dependencyId in mod.Manifest.ResolvedDependencies)
        {
            var dependency = GetRequired(dependencyId, visiting, primary.ModId);
            if (dependency.Manifest.Type == ModType.Game)
            {
                if (!string.Equals(dependency.ModId, primary.ModId, StringComparison.Ordinal))
                {
                    throw ModDiagnostic.Attach(new InvalidOperationException(
                        $"Addon '{mod.ModId}' requires game mod '{dependency.ModId}', but selected primary mod is '{primary.ModId}'. " +
                        $"依赖链：{string.Join(" → ", visiting)} → {dependencyId}。"), "wrong_game", mod.ModId, dependency.ModId, primary.ModId);
                }

                continue;
            }

            VisitAddon(dependencyId, primary, ordered, visited, visiting);
        }

        visiting.RemoveAt(visiting.Count - 1);
        visited.Add(modId);
        ordered.Add(mod);
    }

    private ModContext GetRequired(string modId, List<string>? path = null, string? primary = null) =>
        _mods.TryGetValue(modId, out var mod)
            ? mod
            : throw ModDiagnostic.Attach(new InvalidOperationException($"Required mod '{modId}' is not installed." +
                (path == null ? "" : $" 主包「{primary}」；依赖链：{string.Join(" → ", path.Append(modId))}。")), "missing_dependency", path == null ? modId : string.Join(" → ", path.Append(modId)));
}
