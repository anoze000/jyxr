using System.Collections.Frozen;
using System.Text.Json.Serialization;

namespace Game.Application.Mods;

public sealed record ModCapabilityRequest(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("minVersion")] string MinVersion,
    [property: JsonPropertyName("optional")] bool Optional = false,
    [property: JsonPropertyName("exclusiveGroup")] string? ExclusiveGroup = null);

// A version is the contract of a specific action, independent of the client and package versions.
public sealed class ModCapabilities
{
    public const string SavePolicy = "save.policy";
    public const string Pulse = "rules.pulse";
    public const string Training = "rules.training";
    public const string ProfileQueries = "rules.skill_records";
    public const string BattleModes = "battle.modes";
    public const string StoryPreviews = "story.previews";
    public const string StoryOptions = "story.options";
    public const string StoryFlow = "story.flow";
    public const string Refining = "equipment.refining";
    public const string Forge = "equipment.crafting";
    public const string Mastery = "skill.mastery";
    public const string Companions = "party.companions";
    public const string Payments = "economy.payments";
    public const string Growth = "rules.growth";
    public const string PermanentLimits = "rules.permanentLimits";
    public const string Foundation = "rules.foundation";
    public const string RuleWindows = "rules.windows";
    public const string RuleContext = "rules.context";
    public const string RuleTables = "data.tables";
    public const string Sampling = "rules.sampling";
    public const string SkillSources = "skill.sources";
    public const string ScopedState = "state.scoped";
    public const string DataConstants = "data.constants";
    public const string MediaIndex = "media.index";
    public const string ReadingConditions = "ui.conditions";
    public const string ReadingText = "ui.rich-text";
    public const string TaskReminders = "ui.task-reminders";
    public const string NpcMemories = "story.memories";
    public const string Encounters = "story.encounters";
    public const string ReadingDocuments = "ui.documents";
    public const string ReadingHistory = "ui.reading-history";
    public const string TextMotion = "ui.text-motion";
    public const string ReadingButtons = "ui.buttons";
    public const string TitleMenu = "ui.title";
    // Only the parameter document contract. This grants no pack, layout or code loading rights.
    public const string ThemeParameters = "ui.theme-parameters";
    public const string ThemeSelection = "ui.theme-selection";
    public const string ThemeResources = "ui.theme-resources";
    public const string Pages = "ui.pages";
    public const string Fonts = "ui.fonts";
    public const string Inspection = "ui.inspection";
    public const string TextTemplates = "text.templates";
    public const string Languages = "text.languages";
    public const string Translation = "text.translation";
    public const string InfoPanels = "ui.panels";
    public const string BattleFeedback = "ui.battle.feedback";
    public const string BattleVisuals = "ui.battle.visuals";
    public const string SoundBindings = "ui.sound.bindings";
    public const string PresentationTiming = "ui.presentation.timing";
    public const string PartyTransfer = "party.transfer";
    public const string EquipmentAugment = "equipment.augment";

    internal const string TransferCommand = "party_transfer";
    internal const string AugmentCommand = "augment_equipment";

    private static readonly FrozenDictionary<string, Version> Available =
        new Dictionary<string, Version>(StringComparer.Ordinal)
        {
            [SavePolicy] = new(1, 0),
            [Pulse] = new(1, 0),
            [Training] = new(1, 0),
            [ProfileQueries] = new(1, 0),
            [BattleModes] = new(1, 12),
            [StoryPreviews] = new(1, 0),
            [StoryOptions] = new(1, 0),
            [StoryFlow] = new(1, 3),
            [Refining] = new(1, 0),
            [Forge] = new(1, 0),
            [Mastery] = new(1, 0),
            [Companions] = new(1, 0),
            [Payments] = new(1, 0),
            [Growth] = new(1, 0),
            [Foundation] = new(1, 10),
            [PermanentLimits] = new(1, 0),
            [RuleWindows] = new(1, 2),
            [RuleContext] = new(1, 0),
            [RuleTables] = new(1, 0),
            [Sampling] = new(1, 0),
            [SkillSources] = new(1, 0),
            [ScopedState] = new(1, 0),
            [DataConstants] = new(1, 0),
            [MediaIndex] = new(1, 1),
            [ReadingConditions] = new(1, 0),
            [ReadingText] = new(1, 2),
            [Encounters] = new(1, 0),
            [TaskReminders] = new(1, 0),
            [NpcMemories] = new(1, 0),
            [ReadingDocuments] = new(1, 0),
            [ReadingHistory] = new(1, 0),
            [TextMotion] = new(1, 0),
            [ReadingButtons] = new(1, 0),
            [TitleMenu] = new(1, 0),
            [ThemeParameters] = new(1, 1),
            [ThemeSelection] = new(1, 0),
            [ThemeResources] = new(1, 0),
            [Pages] = new(1, 2),
            [Fonts] = new(1, 0),
            [Inspection] = new(1, 0),
            [TextTemplates] = new(1, 0),
            [Languages] = new(1, 1),
            [Translation] = new(1, 0),
            [InfoPanels] = new(1, 0),
            [BattleFeedback] = new(1, 0),
            [BattleVisuals] = new(1, 0),
            [SoundBindings] = new(1, 1),
            [PresentationTiming] = new(1, 0),
            [PartyTransfer] = new(1, 0),
            [EquipmentAugment] = new(1, 0),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    public static ModCapabilities Empty { get; } = new([], []);
    public bool UsesGuardRules { get; }
    public bool UsesDefeatRules { get; }
    public bool UsesRewards { get; }
    public bool UsesBattleEvents { get; }
    public IReadOnlySet<string> Enabled { get; }
    public IReadOnlySet<string> PulseOwners { get; }
    public IReadOnlyList<string> Warnings { get; }
    public IReadOnlyList<ModDiagnostic> OptionalIssues { get; private init; } = [];

    public IReadOnlyDictionary<string, Core.RollPolicy> LegendRolls { get; }
    public IReadOnlyDictionary<string, ModStateDeclaration> States { get; }
    public IReadOnlyDictionary<string, Core.Definitions.NpcMemoryDeclaration> Memories { get; }

    private ModCapabilities(IEnumerable<string> enabled, List<string> warnings, IReadOnlyList<ModContext>? mods = null)
    {
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        var rules = new Dictionary<string, Core.RollPolicy>(StringComparer.Ordinal);
        foreach (var mod in mods ?? [])
        {
            if (mod.Manifest.LegendRolls is not { } rolls) continue;
            foreach (var (key, value) in rolls)
            {
                if (!owners.TryAdd(key, mod.ModId))
                    throw new InvalidOperationException($"奥义 {key} 的抽样规则冲突：{owners[key]} 和 {mod.ModId}。");
                rules.Add(key, value);
            }
        }
        LegendRolls = rules.ToFrozenDictionary(StringComparer.Ordinal);
        Memories = (mods ?? []).SelectMany(mod => (mod.Manifest.NpcMemories ?? [])
            .Select(d => KeyValuePair.Create(mod.ModId + ":" + d.Key, d)))
            .ToFrozenDictionary(StringComparer.Ordinal);
        States = (mods ?? []).SelectMany(mod => (mod.Manifest.States ?? [])
            .Select(d => new KeyValuePair<string, ModStateDeclaration>(mod.ModId + ":" + d.Key, d)))
            .ToFrozenDictionary(StringComparer.Ordinal);
        UsesGuardRules = mods?.Any(m => RequestsGuardRules(m.Manifest)) == true;
        UsesDefeatRules = mods?.Any(m => RequestsDefeatRules(m.Manifest)) == true;
        UsesRewards = mods?.Any(m => RequestsRewards(m.Manifest)) == true;
        UsesBattleEvents = mods?.Any(m => RequestsBattleEvents(m.Manifest)) == true;
        Enabled = enabled.ToFrozenSet(StringComparer.Ordinal);
        PulseOwners = (mods ?? []).Where(m => m.Manifest.Capabilities?.Any(
            r => r is { Id: Pulse, Optional: false }) == true).Select(m => m.ModId).ToFrozenSet(StringComparer.Ordinal);
        Warnings = warnings.AsReadOnly();
    }

    public static bool RequestsBattleModes(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r is { Id: BattleModes, Optional: false }) == true;

    public static bool RequestsCenterValues(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r is { Id: BattleModes, Optional: false } &&
            Version.Parse(r.MinVersion) >= new Version(1, 12)) == true;

    public static bool RequestsRewards(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r is { Id: BattleModes, Optional: false } &&
            Version.Parse(r.MinVersion) >= new Version(1, 11)) == true;

    public static bool RequestsStatistics(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r is { Id: BattleModes, Optional: false } &&
            Version.Parse(r.MinVersion) >= new Version(1, 10)) == true;

    public static bool RequestsCarry(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r is { Id: BattleModes, Optional: false } &&
            Version.Parse(r.MinVersion) >= new Version(1, 9)) == true;

    public static bool RequestsSeries(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r is { Id: BattleModes, Optional: false } &&
            Version.Parse(r.MinVersion) >= new Version(1, 8)) == true;

    public static bool RequestsStrategy(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r is { Id: BattleModes, Optional: false } &&
            Version.Parse(r.MinVersion) >= new Version(1, 7)) == true;

    public static bool RequestsCandidates(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r is { Id: BattleModes, Optional: false } &&
            Version.Parse(r.MinVersion) >= new Version(1, 6)) == true;

    public static bool RequestsControl(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r is { Id: BattleModes, Optional: false } &&
            Version.Parse(r.MinVersion) >= new Version(1, 5)) == true;

    public static bool RequestsObjectives(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r is { Id: BattleModes, Optional: false } &&
            Version.Parse(r.MinVersion) >= new Version(1, 4)) == true;

    public static bool RequestsFieldRules(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r is { Id: BattleModes, Optional: false } &&
            Version.Parse(r.MinVersion) >= new Version(1, 3)) == true;

    public static bool RequestsEncounter(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r is { Id: BattleModes, Optional: false } &&
            Version.Parse(r.MinVersion) >= new Version(1, 2)) == true;

    public static bool RequestsDeployment(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r is { Id: BattleModes, Optional: false } &&
            Version.Parse(r.MinVersion) >= new Version(1, 1)) == true;

    public static bool RequestsBattleConditions(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r.Id == Foundation && !r.Optional &&
            Version.Parse(r.MinVersion) >= new Version(1, 1)) == true;

    public static bool RequestsImpactRules(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r.Id == Foundation && !r.Optional &&
            Version.Parse(r.MinVersion) >= new Version(1, 10)) == true;

    public static bool RequestsCooldownRules(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r.Id == Foundation && !r.Optional &&
            Version.Parse(r.MinVersion) >= new Version(1, 9)) == true;

    public static bool RequestsGuardRules(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r.Id == Foundation && !r.Optional &&
            Version.Parse(r.MinVersion) >= new Version(1, 8)) == true;

    public static bool RequestsDefeatRules(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r.Id == Foundation && !r.Optional &&
            Version.Parse(r.MinVersion) >= new Version(1, 7)) == true;

    public static bool RequestsBuffRules(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r.Id == Foundation && !r.Optional &&
            Version.Parse(r.MinVersion) >= new Version(1, 6)) == true;

    public static bool RequestsSettlement(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r.Id == Foundation && !r.Optional &&
            Version.Parse(r.MinVersion) >= new Version(1, 5)) == true;

    public static bool RequestsPermanentLimits(ModManifest manifest) =>
        manifest.SaveImpact == SaveImpact.Structural && RequestsSettlement(manifest) && manifest.Capabilities!.Any(r => r.Id == PermanentLimits && !r.Optional);

    public static bool RequestsDamageStages(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r.Id == Foundation && !r.Optional &&
            Version.Parse(r.MinVersion) >= new Version(1, 4)) == true;

    public static bool RequestsBattleSpace(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r.Id == Foundation && !r.Optional &&
            Version.Parse(r.MinVersion) >= new Version(1, 3)) == true;

    public static bool RequestsSkillPayments(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r.Id == Foundation && !r.Optional &&
            Version.Parse(r.MinVersion) >= new Version(1, 2)) == true;

    public static bool RequestsEffectChains(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r.Id == RuleWindows && !r.Optional &&
            Version.Parse(r.MinVersion) >= new Version(1, 2)) == true;

    public static bool RequestsBattleEvents(ModManifest manifest) =>
        manifest.Capabilities?.Any(r => r.Id == RuleWindows && !r.Optional &&
            Version.Parse(r.MinVersion) >= new Version(1, 1)) == true;

    public bool Supports(string id, string minVersion = "1.0") =>
        Enabled.Contains(id) && IsSupportedVersion(id, minVersion);

    // Offline publication can check a single declaration before a loadout exists.
    public static bool IsSupportedVersion(string id, string minVersion) =>
        Available.TryGetValue(id, out var supported) && IsCompatible(supported, ParseVersion(minVersion, id));

    private static bool IsCompatible(Version current, Version minimum) =>
        current.Major == minimum.Major && current >= minimum;

    private static Version ParseVersion(string value, string field)
    {
        if (!Version.TryParse(value, out var version) || version.Major < 1 ||
            version.Build != -1 || version.ToString() != value)
            throw new InvalidOperationException($"{field} 的能力版本应为 主版.次版（如 1.0），实际为「{value}」。");
        return version;
    }

    internal static bool IsKey(string value) => !string.IsNullOrEmpty(value) &&
        value.Split('.').All(static part => part.Length > 0 &&
            part.All(static c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'));

    private static void ValidateMemories(ModManifest manifest)
    {
        if (manifest.NpcMemories is not { Count: > 0 } events) return;
        if (manifest.Capabilities?.Any(r => r is { Id: NpcMemories, Optional: false }) != true)
            throw new InvalidOperationException($"{manifest.Id}: npcMemories 需要必选 {NpcMemories}。");

        var keys = (manifest.States ?? []).Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
        var identities = new Dictionary<string, Core.Definitions.NpcIdentity>(StringComparer.Ordinal);
        var instances = new Dictionary<string, Core.Definitions.NpcIdentity>(StringComparer.Ordinal);
        foreach (var entry in events)
        {
            if (entry == null || !IsKey(entry.Key) || !keys.Add(entry.Key) ||
                entry.Scope is not ("round" or "save" or "profile") ||
                (entry.Scope == "round" ? entry.Actors != null : entry.Actors is not { Count: > 0 }))
                throw new InvalidOperationException($"{manifest.Id}: 经历 {entry?.Key} 的键重复、格式或保留范围错误；跨周目和档案须绑定持久身份。");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var actor in entry.Actors ?? [])
            {
                if (actor == null || !IsKey(actor.Identity) || !seen.Add(actor.Identity) ||
                    string.IsNullOrWhiteSpace(actor.Instance) || actor.Instance.Trim() != actor.Instance ||
                    string.IsNullOrWhiteSpace(actor.Character) || actor.Character.Trim() != actor.Character ||
                    identities.TryGetValue(actor.Identity, out var known) && known != actor ||
                    instances.TryGetValue(actor.Instance, out var bound) && bound != actor)
                    throw new InvalidOperationException($"{manifest.Id}:{entry.Key} 的持久身份缺失、重复或绑定冲突。");
                identities[actor.Identity] = instances[actor.Instance] = actor;
            }
        }
    }

    // A translation can only consume one directly pinned source. ModDependencies
    // checks its actual load order and version, including manually built loadouts.
    public static (string Target, string Version)? TranslationDependency(ModManifest manifest)
    {
        if (manifest.Capabilities?.Any(r => r?.Id == Translation) != true) return null;
        if (manifest.Type != ModType.Addon || manifest.SaveImpact != SaveImpact.None ||
            manifest.Capabilities is not [{ Optional: false, ExclusiveGroup: null }] ||
            manifest.ResolvedDependencies is not [var target] ||
            manifest.DependencyVersions is not { Count: 1 } pins ||
            !pins.TryGetValue(target, out var version) || string.IsNullOrWhiteSpace(version))
            throw new InvalidOperationException($"{manifest.Id}: {Translation} 必须是纯展示 addon 的唯一必选能力，" +
                "saveImpact 为 none，dependencies 与 dependencyVersions 需指定唯一目标及版本。");
        if (manifest.ResolvedPacks.Count != 0 || manifest.ResolvedAssemblies.Count != 0 ||
            manifest.States is { Count: > 0 } || manifest.NpcMemories is { Count: > 0 } ||
            manifest.LegendRolls is { Count: > 0 } || manifest.OfficialAddons != null ||
            manifest.TitleMenu != null || manifest.TitleStyle != null || manifest.TitleNavigation != null)
            throw new InvalidOperationException($"{manifest.Id}: 独立译包不能声明玩法、资源包或标题界面。");
        return (target, version);
    }

    internal static void ValidateDeclarations(ModManifest manifest)
    {
        manifest.Saves?.Validate(manifest);
        _ = TranslationDependency(manifest);
        if (manifest.LegendRolls is { Count: > 0 } rolls)
        {
            if (manifest.Capabilities?.Any(r => r is { Id: Sampling, Optional: false }) != true)
                throw new InvalidOperationException($"{manifest.Id} 的 legendRolls 需要必需能力 {Sampling}。");
            foreach (var (key, policy) in rolls)
            {
                if (string.IsNullOrWhiteSpace(key) || policy is null)
                    throw new InvalidOperationException($"{manifest.Id} 含无效奥义抽样声明。");
                policy.Validate();
            }
        }
        if (manifest.States is { Count: > 0 } declarations)
        {
            if (manifest.Capabilities?.Any(r => r is { Id: ScopedState, Optional: false }) != true)
                throw new InvalidOperationException($"{manifest.Id}: states 需要必需能力 {ScopedState}。");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in declarations)
            {
                if (d is null || !keys.Add(d.Key))
                    throw new InvalidOperationException($"{manifest.Id}: states 含空项或重复键 {d?.Key}。");
                d.Validate(manifest.Id);
            }
        }
        ValidateMemories(manifest);
        if (manifest.Capabilities is not { Count: > 0 } requests) return;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            var field = $"MOD「{manifest.Id}」capabilities[{i}]";
            if (request is null || !IsKey(request.Id) || !seen.Add(request.Id))
                throw new InvalidOperationException($"{field}.id 无效或重复。");
            ParseVersion(request.MinVersion, $"{field}.minVersion");
            if (request.ExclusiveGroup is { } group && !IsKey(group))
                throw new InvalidOperationException($"{field}.exclusiveGroup 无效。");
        }
        if (requests.Any(r => r is { Id: PermanentLimits, Optional: false }) &&
            (manifest.SaveImpact != SaveImpact.Structural || !RequestsSettlement(manifest)))
            throw new InvalidOperationException($"{manifest.Id}: {PermanentLimits} 需要 structural 和必选 {Foundation} 1.5。");
    }

    internal static ModCapabilities Resolve(IReadOnlyList<ModContext> mods, ModDependencies dependencies)
    {
        foreach (var mod in mods) ValidateDeclarations(mod.Manifest);
        if (!mods.Any(static mod => mod.Manifest.Capabilities is { Count: > 0 })) return Empty;

        var enabled = new HashSet<string>(StringComparer.Ordinal);
        var owners = new Dictionary<string, (string Source, string Id)>(StringComparer.Ordinal);
        var warnings = new List<string>();
        var optional = new List<ModDiagnostic>();
        foreach (var mod in mods)
        {
            if (mod.Manifest.Capabilities is not { Count: > 0 } requests) continue;
            var context = dependencies.Describe(mod);
            for (var i = 0; i < requests.Count; i++)
            {
                var request = requests[i];
                var source = $"{context} capabilities[{i}]（{request.Id}）";
                if (!Available.TryGetValue(request.Id, out var supported) ||
                    !IsCompatible(supported, ParseVersion(request.MinVersion, source)))
                {
                    var actual = supported is null ? "未提供" : supported.ToString();
                    var message = $"{source} 需要 {request.MinVersion}，当前引擎{(supported is null ? "" : "提供 ")}{actual}。";
                    if (request.Optional)
                    {
                        warnings.Add(message + "此可选项不可用。");
                        optional.Add(new("optional", mod.ModId, request.Id, request.MinVersion));
                        continue;
                    }
                    throw ModDiagnostic.Attach(new InvalidOperationException(message), "feature", mod.ModId, request.Id, request.MinVersion);
                }

                if (request.Id is not (MediaIndex or ReadingConditions or ReadingText or ReadingDocuments or TaskReminders or ReadingHistory or TextMotion or ReadingButtons or Inspection or TitleMenu or ThemeParameters or ThemeSelection or ThemeResources or Pages or Fonts or TextTemplates or Languages or Translation or InfoPanels or BattleFeedback or BattleVisuals or SoundBindings or PresentationTiming) && mod.Manifest.SaveImpact < SaveImpact.Gameplay)
                    throw new InvalidOperationException($"{source} 会改变游戏状态，saveImpact 至少为 gameplay。");
                if (request.ExclusiveGroup is { } group)
                {
                    if (!owners.TryAdd(group, (source, mod.ModId)))
                        throw ModDiagnostic.Attach(new InvalidOperationException($"互斥组「{group}」同时由 {owners[group].Source} 和 {source} 占用。"),
                            "conflict", group, owners[group].Id, mod.ModId);
                }
                enabled.Add(request.Id);
            }
        }

        return new ModCapabilities(enabled, warnings, mods) { OptionalIssues = optional.AsReadOnly() };
    }
}
