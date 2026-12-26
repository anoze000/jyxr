using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Definitions;
using Game.Core.Serialization;
using Game.Core.Story;

namespace Game.Content.Loading;

public sealed record ModContentInput(
    string ModId,
    string ModDirectoryPath,
    bool Required)
{
    public Version? RequiredStoryFlow { get; init; }
    public bool EnableStoryFlow
    {
        get => RequiredStoryFlow != null;
        init => RequiredStoryFlow = value ? new Version(1, 0) : null;
    }
    public bool EnableRefining { get; init; }
    public bool EnableForge { get; init; }
    public bool EnableMastery { get; init; }
    public bool EnableCompanions { get; init; }
    public bool EnablePayments { get; init; }
    public bool EnableGrowth { get; init; }
    public bool EnableFoundation { get; init; }
    public bool EnableBattleConditions { get; init; }
    public bool EnableBattleModes { get; init; }
    public bool EnableDeployment { get; init; }
    public bool EnableEncounter { get; init; }
    public bool EnableCenterValues { get; init; }
    public bool EnableRewards { get; init; }
    public bool EnableStatistics { get; init; }
    public bool EnableCarry { get; init; }
    public bool EnableSeries { get; init; }
    public bool EnableStrategy { get; init; }
    public bool EnableCandidates { get; init; }
    public bool EnableControl { get; init; }
    public bool EnableObjectives { get; init; }
    public bool EnableFieldRules { get; init; }
    public bool EnableImpactRules { get; init; }
    public bool EnableCooldownRules { get; init; }
    public bool EnableGuardRules { get; init; }
    public bool EnableDefeatRules { get; init; }
    public bool EnableBuffRules { get; init; }
    public bool EnableSettlement { get; init; }
    public bool AllowPermanentLimits { get; init; }
    public bool EnableDamageStages { get; init; }
    public bool EnableBattleSpace { get; init; }
    public bool EnableSkillPayments { get; init; }
    public bool EnableWindows { get; init; }
    public bool EnableEffectChains { get; init; }
    public bool EnableBattleEvents { get; init; }
    public IReadOnlyDictionary<string, Game.Core.Battle.BattleStateField>? BattleFields { get; init; }
    public bool EnableContext { get; init; }
    public bool EnablePulse { get; init; }
    public bool EnableTraining { get; init; }
    public bool EnableSkillRecords { get; init; }
    public bool EnableTables { get; init; }
    public bool EnableConstants { get; init; }
    public bool EnableMediaIndex { get; init; }
    public bool EnableMediaLocales { get; init; }
    public bool EnableThemeResources { get; init; }
    public bool EnableThemeSelection { get; init; }
    public Version? ThemeParameterVersion { get; init; }
    public bool EnablePages { get; init; }
    public bool EnablePageBindings { get; init; }
    public bool EnableTitlePage { get; init; }
    public bool EnableFonts { get; init; }
    public IReadOnlyList<string> ThemeDependencies { get; init; } = [];
    public bool IsOfficialAddon { get; init; }
    public bool EnableDialogueLines { get; init; }
    public ReadingConditionSource? ConditionSource { get; init; }
    public bool EnableTextTemplates { get; init; }
    public bool EnableLanguages { get; init; }
    public string? LanguageKeyDirectory { get; init; }
    public (string Key, string Original)? ListingName { get; init; }
    public (string Key, string Original)? ListingDescription { get; init; }
    public string? ModVersion { get; init; }
    public (string Target, string Version)? TranslationDependency { get; init; }
    public bool EnableInfoPanels { get; init; }
    public bool EnableBattleFeedback { get; init; }
    public bool EnableBattleVisuals { get; init; }
    public bool EnableSoundBindings { get; init; }
    public bool EnablePresentationTiming { get; init; }
    public string DataDirectoryPath => Path.Combine(ModDirectoryPath, "data");
    public string PatchDirectoryPath => Path.Combine(ModDirectoryPath, "patches");
}

public sealed partial class JsonContentLoader
{
    internal static JsonSerializerOptions ContentJson { get; } = CreateContentJson();

    public InMemoryContentRepository LoadFromFile(string filePath)
    {
        var json = File.ReadAllText(filePath);
        var package = JsonSerializer.Deserialize<ContentPackage>(json, ContentJson)
            ?? throw new InvalidOperationException("Unable to deserialize content package.");
        return LoadFromPackage(package);
    }

    public InMemoryContentRepository LoadFromDirectory(string directoryPath) =>
        LoadFromPackage(LoadPackageFromDirectory(directoryPath), LoadStoryScripts(directoryPath));

    public InMemoryContentRepository LoadFromMods(IReadOnlyList<ModContentInput> inputs)
        => LoadModContent(inputs).Repository;

    public LoadedModContent LoadModContent(IReadOnlyList<ModContentInput> inputs) =>
        ModContentLoader.Load(inputs, this);

    public InMemoryContentRepository LoadFromPackage(
        ContentPackage package,
        IReadOnlyDictionary<string, StoryScript>? storyScripts = null)
    {
        var repository = BuildRepository(package, storyScripts ?? new Dictionary<string, StoryScript>(StringComparer.Ordinal));
        ValidateRepository(repository);
        return repository;
    }

    internal InMemoryContentRepository LoadModPackage(
        ContentPackage package,
        IReadOnlyDictionary<string, StoryScript> scripts,
        IReadOnlyDictionary<string, Game.Core.Definitions.GameConstant> constants,
        IReadOnlySet<string> readers,
        RuleCatalog tables,
        IReadOnlySet<string> tableReaders,
        IReadOnlySet<string> contextReaders,
        IReadOnlyDictionary<string, Version> flowReaders,
        IReadOnlySet<string> foundationReaders,
        IReadOnlyList<ContentOrigin> origins,
        IReadOnlyList<ModContentInput> inputs)
    {
        var repository = BuildRepository(package, scripts);
        repository.Constants = constants;
        repository.ConstantReaders = readers;
        repository.Tables = tables;
        repository.TableReaders = tableReaders;
        repository.ContextReaders = contextReaders;
        repository.PulseOwners = inputs.Where(i => i.EnablePulse).Select(i => i.ModId).ToHashSet(StringComparer.Ordinal);
        repository.TrainingOwners = inputs.Where(i => i.EnableTraining).Select(i => i.ModId).ToHashSet(StringComparer.Ordinal);
        repository.SkillRecordReaders = inputs.Where(i => i.EnableSkillRecords).Select(i => i.ModId).ToHashSet(StringComparer.Ordinal);
        repository.FlowReaders = flowReaders;
        repository.FoundationReaders = foundationReaders;
        if (flowReaders.Count != 0)
        {
            foreach (var (id, entry) in repository.StorySegments)
                if (flowReaders.ContainsKey(entry.ScriptId.Split('/')[0]))
                    repository.StorySegments[id] = entry with { UsesStoryFlow = true };
        }
        ReadingConditionLoader.Bind(inputs, repository);
        EncounterLoader.Bind(inputs, repository);
        ForgeLoader.Bind(inputs, repository);
        MasteryLoader.Bind(inputs, repository);
        CompanionsLoader.Bind(inputs, repository);
        PaymentsLoader.Bind(inputs, repository);
        ProgressionLoader.Bind(inputs, repository);
        FoundationLoader.Bind(inputs, repository);
        BattleModeLoader.Bind(inputs, repository);
        ValidateMapExtensions(repository, origins);
        return repository;
    }

    internal static void Ensure([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static JsonSerializerOptions CreateContentJson() =>
        new(GameJson.Default)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };
}
