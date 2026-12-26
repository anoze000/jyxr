using System.Text.Json;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Story;
using Game.Expressions;

namespace Game.Content.Loading;

public sealed partial class JsonContentLoader
{
    private const string AchievementResourceGroup = "nick";
    private const string AchievementResourcePrefix = AchievementResourceGroup + ".";
    private static readonly ExpressionFunctionRegistry RandomAffixExpressionFunctions =
        new ExpressionFunctionRegistryBuilder()
            .AddLibrary(new CoreExpressionFunctions())
            .Build();
    private static readonly IReadOnlyDictionary<string, ExpressionValueKind> RandomAffixVariables =
        new Dictionary<string, ExpressionValueKind>(StringComparer.Ordinal)
        {
            ["item_level"] = ExpressionValueKind.Number,
            ["round"] = ExpressionValueKind.Number,
        };
    private static readonly IReadOnlyDictionary<string, ExpressionValueKind> RandomAffixCandidateVariables =
        new Dictionary<string, ExpressionValueKind>(StringComparer.Ordinal)
        {
            ["item_level"] = ExpressionValueKind.Number,
            ["round"] = ExpressionValueKind.Number,
            ["skill_hard"] = ExpressionValueKind.Number,
        };

    private readonly ExpressionAnalyzer _expressionAnalyzer = new();

    internal void ValidateRepository(InMemoryContentRepository repository)
    {
        ValidateResources(repository);
        ValidateMediaReferences(repository);
        ValidateCharacters(repository);
        ValidateBattles(repository);
        ValidateBattleHookAffixes(repository);
        ValidateScopedBattleEffects(repository);
        ValidateSkillBuffs(repository);
        ValidateSkillAffixes(repository);
        ValidateSpecialSkills(repository);
        ValidateItemReferences(repository);
        ValidateEquipmentRandomAffixTables(repository);
        ValidateShops(repository);
        ValidateLegendSkills(repository);
        ValidateWorldTriggers(repository);
        ValidateMaps(repository);
        ValidateTowers(repository);
        ValidateStoryContent(repository);
    }

    private static void ValidateMaps(InMemoryContentRepository repository)
    {
        foreach (var map in repository.Maps.Values)
        {
            var locationsById = new Dictionary<string, MapLocationDefinition>(StringComparer.Ordinal);
            foreach (var location in map.Locations)
            {
                Ensure(locationsById.TryAdd(location.Id, location),
                    $"Map '{map.Id}' contains duplicate location id '{location.Id}'.");
            }

            if (map.Kind == MapKind.Large)
            {
                Ensure(double.IsFinite(map.TravelSpeed) && map.TravelSpeed > 0d,
                    $"Large map '{map.Id}' must have a positive finite travelSpeed.");
                Ensure(!string.IsNullOrWhiteSpace(map.DefaultLocation),
                    $"Large map '{map.Id}' must define defaultLocation.");
                Ensure(locationsById.ContainsKey(map.DefaultLocation!),
                    $"Large map '{map.Id}' defaultLocation '{map.DefaultLocation}' does not reference one of its locations.");
            }
            else
            {
                Ensure(map.TravelSpeed == 0d,
                    $"Small map '{map.Id}' cannot define travelSpeed.");
                Ensure(map.DefaultLocation is null,
                    $"Small map '{map.Id}' cannot define defaultLocation.");
            }

            foreach (var location in map.Locations)
            {
                var owner = $"Map '{map.Id}' location '{location.Id}'";
                var eventIds = new HashSet<string>(StringComparer.Ordinal);
                if (map.Kind == MapKind.Large)
                {
                    Ensure(location.Position is not null, $"{owner} must define a position.");
                    var position = location.Position!.Value;
                    Ensure(
                        position.X >= 0 && position.X <= LargeMapCoordinateSpace.Width &&
                        position.Y >= 0 && position.Y <= LargeMapCoordinateSpace.Height,
                        $"{owner} position ({position.X}, {position.Y}) exceeds large-map coordinate space " +
                        $"{LargeMapCoordinateSpace.Width}x{LargeMapCoordinateSpace.Height}.");
                }

                if (location.NoEventImage is not null)
                {
                    Ensure(!string.IsNullOrWhiteSpace(location.NoEventImage),
                        $"{owner} has an empty noEventImage.");
                }

                Ensure(!location.HideWhenNoEvent || location.NoEventImage is null,
                    $"{owner} cannot define noEventImage when hideWhenNoEvent is true.");

                foreach (var mapEvent in location.Events)
                {
                    Ensure(!string.IsNullOrWhiteSpace(mapEvent.Id), $"{owner} has an event with an empty id.");
                    Ensure(eventIds.Add(mapEvent.Id),
                        $"{owner} contains duplicate event id '{mapEvent.Id}'.");
                }
            }
        }
    }

    private static void ValidateResources(InMemoryContentRepository repository)
    {
        foreach (var resource in repository.Resources.Values)
        {
            Ensure(!resource.Id.Contains('/'),
                $"Resource ID '{resource.Id}' cannot contain '/'.");
            Ensure(resource.Tags is not null, $"Resource '{resource.Id}' has null tags.");
            var tags = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tag in resource.Tags!)
            {
                Ensure(!string.IsNullOrWhiteSpace(tag), $"Resource '{resource.Id}' has an empty tag.");
                Ensure(tags.Add(tag), $"Resource '{resource.Id}' contains tag '{tag}' more than once.");
            }
        }
    }

    private static void ValidateMediaReferences(InMemoryContentRepository repository)
    {
        foreach (var character in repository.Characters.Values)
        {
            ValidateOptionalMediaReference(character.Portrait, MediaAssetKind.Texture,
                $"Character '{character.Id}' portrait", repository);
        }

        foreach (var item in repository.Items.Values)
        {
            ValidateOptionalMediaReference(item.Picture, MediaAssetKind.Texture,
                $"Item '{item.Id}' picture", repository);
        }

        foreach (var skill in repository.ExternalSkills.Values)
        {
            ValidateSkillMediaReferences(skill.Id, skill.Icon, skill.Audio, skill.FormSkills, repository);
        }

        foreach (var skill in repository.InternalSkills.Values)
        {
            ValidateSkillMediaReferences(skill.Id, skill.Icon, null, skill.FormSkills, repository);
        }

        foreach (var skill in repository.SpecialSkills.Values)
        {
            ValidateOptionalMediaReference(skill.Icon, MediaAssetKind.Texture,
                $"SpecialSkill '{skill.Id}' icon", repository);
            ValidateOptionalMediaReference(skill.Audio, MediaAssetKind.Audio,
                $"SpecialSkill '{skill.Id}' audio", repository);
        }

        foreach (var battle in repository.Battles.Values)
        {
            ValidateRequiredMediaReference(battle.Background, MediaAssetKind.Texture,
                $"Battle '{battle.Id}' background", repository);
            ValidateOptionalMediaReference(battle.Music, MediaAssetKind.Audio,
                $"Battle '{battle.Id}' music", repository);
        }

        foreach (var map in repository.Maps.Values)
        {
            ValidateOptionalMediaReference(map.Picture, MediaAssetKind.Texture,
                $"Map '{map.Id}' picture", repository);
            foreach (var music in map.Musics)
            {
                ValidateRequiredMediaReference(music, MediaAssetKind.Audio,
                    $"Map '{map.Id}' music", repository);
            }

            foreach (var location in map.Locations)
            {
                var owner = $"Map '{map.Id}' location '{location.Id}'";
                ValidateOptionalMediaReference(location.Picture, MediaAssetKind.Texture,
                    $"{owner} picture", repository);
                ValidateOptionalMediaReference(location.NoEventImage, MediaAssetKind.Texture,
                    $"{owner} noEventImage", repository);
                foreach (var mapEvent in location.Events)
                {
                    ValidateOptionalMediaReference(mapEvent.Image, MediaAssetKind.Texture,
                        $"{owner} event '{mapEvent.Id}' image", repository);
                }
            }
        }

        foreach (var shop in repository.Shops.Values)
        {
            ValidateOptionalMediaReference(shop.Background, MediaAssetKind.Texture,
                $"Shop '{shop.Id}' background", repository);
            ValidateOptionalMediaReference(shop.Music, MediaAssetKind.Audio,
                $"Shop '{shop.Id}' music", repository);
        }

        foreach (var sect in repository.Sects.Values)
        {
            ValidateOptionalMediaReference(sect.Portrait, MediaAssetKind.Texture,
                $"Sect '{sect.Id}' portrait", repository);
            ValidateOptionalMediaReference(sect.Background, MediaAssetKind.Texture,
                $"Sect '{sect.Id}' background", repository);
        }
    }

    private static void ValidateSkillMediaReferences(
        string skillId,
        string? icon,
        string? audio,
        IReadOnlyList<FormSkillDefinition> forms,
        InMemoryContentRepository repository)
    {
        ValidateOptionalMediaReference(icon, MediaAssetKind.Texture,
            $"Skill '{skillId}' icon", repository);
        ValidateOptionalMediaReference(audio, MediaAssetKind.Audio,
            $"Skill '{skillId}' audio", repository);
        foreach (var form in forms)
        {
            ValidateOptionalMediaReference(form.Icon, MediaAssetKind.Texture,
                $"Skill '{skillId}' form '{form.Id}' icon", repository);
            ValidateOptionalMediaReference(form.Audio, MediaAssetKind.Audio,
                $"Skill '{skillId}' form '{form.Id}' audio", repository);
        }
    }

    internal static void ValidateGameConfigMediaReferences(
        Game.Core.Model.GameConfig config,
        InMemoryContentRepository repository)
    {
        ValidateRequiredMediaReference(config.MainMenuBackground, MediaAssetKind.Texture,
            "Game config mainMenuBackground", repository);
        ValidateRequiredMediaReference(config.MainMenuMusic, MediaAssetKind.Audio,
            "Game config mainMenuMusic", repository);
        foreach (var portrait in config.SelectablePortraitIds)
        {
            ValidateRequiredMediaReference(portrait, MediaAssetKind.Texture,
                "Game config selectablePortraitIds", repository);
        }

        foreach (var music in config.RandomBattleMusics)
        {
            ValidateRequiredMediaReference(music, MediaAssetKind.Audio,
                "Game config randomBattleMusics", repository);
        }
    }

    private static void ValidateOptionalMediaReference(
        string? reference,
        MediaAssetKind assetKind,
        string owner,
        InMemoryContentRepository repository)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return;
        }

        ValidateRequiredMediaReference(reference, assetKind, owner, repository);
    }

    private static void ValidateRequiredMediaReference(
        string? reference,
        MediaAssetKind assetKind,
        string owner,
        InMemoryContentRepository repository)
    {
        var resolution = MediaReferenceResolver.Resolve(reference, assetKind, repository);
        Ensure(resolution.IsSuccess, $"{owner} is invalid: {resolution.Error}");
    }

    private static void ValidateItemTags(InMemoryContentRepository repository)
    {
        foreach (var tag in repository.ItemTags.Values)
        {
            Ensure(!string.IsNullOrWhiteSpace(tag.Id), "ItemTag definition has empty id.");
            Ensure(!string.IsNullOrWhiteSpace(tag.Name), $"ItemTag '{tag.Id}' has empty name.");
            Ensure(tag.Order >= 0, $"ItemTag '{tag.Id}' has invalid order '{tag.Order}'.");
        }

        foreach (var item in repository.Items.Values)
        {
            var itemTagIds = item.TagIds;
            Ensure(itemTagIds is not null, $"Item '{item.Id}' has null item tag ids.");

            var tagIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tagId in itemTagIds!)
            {
                Ensure(!string.IsNullOrWhiteSpace(tagId), $"Item '{item.Id}' has an empty item tag id.");
                Ensure(tagIds.Add(tagId), $"Item '{item.Id}' references item tag '{tagId}' more than once.");
                Ensure(repository.ItemTags.ContainsKey(tagId),
                    $"Item '{item.Id}' references missing item tag '{tagId}'.");
            }
        }
    }

    private static void ValidateSkillBuffs(InMemoryContentRepository repository)
    {
        foreach (var skill in repository.ExternalSkills.Values)
        {
            Ensure(double.IsFinite(skill.LifestealRate) && skill.LifestealRate >= 0d,
                $"ExternalSkill '{skill.Id}' has invalid lifestealRate '{skill.LifestealRate}'.");
            ValidateSkillBuffs(skill.Buffs, $"ExternalSkill '{skill.Id}'");
        }

        var forms = repository.ExternalSkills.Values.SelectMany(skill => skill.FormSkills)
            .Concat(repository.InternalSkills.Values.SelectMany(skill => skill.FormSkills));
        foreach (var formSkill in forms)
        {
            if (formSkill.LifestealRate is { } rate)
            {
                Ensure(double.IsFinite(rate) && rate >= 0d,
                    $"FormSkill '{formSkill.Id}' has invalid lifestealRate '{rate}'.");
            }
            ValidateSkillBuffs(formSkill.Buffs, $"FormSkill '{formSkill.Id}'");
        }

        foreach (var skill in repository.SpecialSkills.Values)
        {
            ValidateSkillBuffs(skill.Buffs, $"SpecialSkill '{skill.Id}'");
        }

        foreach (var skill in repository.LegendSkills)
        {
            ValidateSkillBuffs(skill.Buffs, $"LegendSkill '{skill.Id}'");
        }
    }

    private static void ValidateSkillBuffs(
        IEnumerable<SkillBuffDefinition> buffs,
        string ownerName)
    {
        foreach (var buff in buffs)
        {
            Ensure(buff.Level >= 0, $"{ownerName} has buff '{buff.Id}' with invalid level '{buff.Level}'.");
            Ensure(buff.Duration >= 1, $"{ownerName} has buff '{buff.Id}' with invalid duration '{buff.Duration}'.");
            if (buff.Chance is { } chance)
            {
                Ensure(chance is >= 0 and <= 100,
                    $"{ownerName} has buff '{buff.Id}' with invalid chance '{chance}'.");
            }
        }
    }

    private static void ValidateWorldTriggers(InMemoryContentRepository repository)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var trigger in repository.WorldTriggers)
        {
            Ensure(!string.IsNullOrWhiteSpace(trigger.Id), "WorldTrigger definition has empty id.");
            Ensure(ids.Add(trigger.Id), $"WorldTrigger '{trigger.Id}' is duplicated.");
        }
    }

    private static void ValidateCharacters(InMemoryContentRepository repository)
    {
        foreach (var character in repository.Characters.Values)
        {
            Ensure(character.InternalSkills.Count(skill => skill.Equipped) <= 1,
                $"Character '{character.Id}' has more than one equipped internal skill.");
        }
    }

    private void ValidateEquipmentRandomAffixTables(InMemoryContentRepository repository)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var table in repository.EquipmentRandomAffixTables)
        {
            Ensure(!string.IsNullOrWhiteSpace(table.Id),
                "Equipment random affix table has empty id.");
            Ensure(ids.Add(table.Id),
                $"Equipment random affix table '{table.Id}' is duplicated.");
            ValidateRandomAffixExpression(
                table.When,
                RandomAffixVariables,
                ExpressionValueKind.Boolean,
                $"Equipment random affix table '{table.Id}' when");
            Ensure(table.Options.Count > 0,
                $"Equipment random affix table '{table.Id}' has no options.");

            foreach (var option in table.Options)
            {
                Ensure(option.Weight > 0,
                    $"Equipment random affix option '{option.Kind}' must have positive weight.");
                var usesPool = option.Kind is EquipmentRandomAffixKind.Talent or EquipmentRandomAffixKind.Speed;
                Ensure(usesPool == (option.Pool.Count > 0),
                    usesPool
                        ? $"Equipment random affix option '{option.Kind}' must declare a non-empty pool."
                        : $"Equipment random affix option '{option.Kind}' cannot declare a pool.");
                Ensure((option.Kind == EquipmentRandomAffixKind.WeaponBonus) == (option.WeaponType is not null),
                    option.Kind == EquipmentRandomAffixKind.WeaponBonus
                        ? "Equipment random affix weapon bonus option must declare weaponType."
                        : $"Equipment random affix option '{option.Kind}' cannot declare weaponType.");

                var usesHard = IsSkillRandomAffix(option.Kind);
                Ensure(usesHard == (option.CandidateWhen is not null),
                    usesHard
                        ? $"Equipment random affix option '{option.Kind}' must declare candidateWhen."
                        : $"Equipment random affix option '{option.Kind}' cannot declare candidateWhen.");
                if (option.CandidateWhen is not null)
                {
                    ValidateRandomAffixExpression(
                        option.CandidateWhen,
                        RandomAffixCandidateVariables,
                        ExpressionValueKind.Boolean,
                        $"Equipment random affix option '{option.Kind}' candidateWhen");
                }

                var expectedRangeCount = GetRandomAffixRangeCount(option.Kind);
                Ensure(option.Ranges.Count == expectedRangeCount,
                    $"Equipment random affix option '{option.Kind}' requires {expectedRangeCount} ranges, got {option.Ranges.Count}.");
                var rangeVariables = usesHard ? RandomAffixCandidateVariables : RandomAffixVariables;
                for (var rangeIndex = 0; rangeIndex < option.Ranges.Count; rangeIndex++)
                {
                    var range = option.Ranges[rangeIndex];
                    ValidateRandomAffixExpression(
                        range.Min,
                        rangeVariables,
                        ExpressionValueKind.Number,
                        $"Equipment random affix option '{option.Kind}' range {rangeIndex} min");
                    ValidateRandomAffixExpression(
                        range.Max,
                        rangeVariables,
                        ExpressionValueKind.Number,
                        $"Equipment random affix option '{option.Kind}' range {rangeIndex} max");
                    if (range.Mode == EquipmentRandomAffixRangeMode.WholeNumber)
                    {
                        Ensure(range.DecimalPlaces == 0,
                            $"Equipment random affix option '{option.Kind}' integer range cannot declare decimalPlaces.");
                    }
                    else
                    {
                        Ensure(range.DecimalPlaces is >= 1 and <= 15,
                            $"Equipment random affix option '{option.Kind}' decimal range requires decimalPlaces from 1 to 15.");
                    }
                }

                if (option.Kind == EquipmentRandomAffixKind.Talent)
                {
                    Ensure(option.Pool.Count > 0,
                        "Equipment random affix talent option must have a non-empty pool.");
                    foreach (var talentId in option.Pool)
                    {
                        Ensure(repository.Talents.ContainsKey(talentId),
                            $"Equipment random affix talent '{talentId}' does not exist.");
                    }
                }

                if (option.Kind == EquipmentRandomAffixKind.Speed)
                {
                    Ensure(option.Pool.Count > 0,
                        "Equipment random affix speed option must have a non-empty pool.");
                    foreach (var value in option.Pool)
                    {
                        Ensure(double.TryParse(value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed),
                            $"Equipment random affix speed value '{value}' is invalid.");
                    }
                }
            }
        }
    }

    private static bool IsSkillRandomAffix(EquipmentRandomAffixKind kind) => kind is
        EquipmentRandomAffixKind.ExternalSkillBonus or
        EquipmentRandomAffixKind.InternalSkillBonus or
        EquipmentRandomAffixKind.FormSkillBonus or
        EquipmentRandomAffixKind.LegendSkillBonus;

    private static int GetRandomAffixRangeCount(EquipmentRandomAffixKind kind) => kind switch
    {
        EquipmentRandomAffixKind.AttackCombo or EquipmentRandomAffixKind.DefenceCombo or
            EquipmentRandomAffixKind.LegendSkillBonus => 2,
        EquipmentRandomAffixKind.Talent or EquipmentRandomAffixKind.Speed => 0,
        _ => 1,
    };

    private void ValidateRandomAffixExpression(
        ParsedExpression expression,
        IReadOnlyDictionary<string, ExpressionValueKind> variables,
        ExpressionValueKind expectedKind,
        string context)
    {
        var diagnostics = _expressionAnalyzer.Analyze(
            expression.Root,
            RandomAffixExpressionFunctions,
            variables,
            expectedKind);
        var errors = diagnostics
            .Where(static diagnostic => diagnostic.Severity == ExpressionDiagnosticSeverity.Error)
            .Select(static diagnostic => diagnostic.Message)
            .ToArray();
        Ensure(errors.Length == 0, $"{context} is invalid: {string.Join("; ", errors)}");
    }

    private static void ValidateSpecialSkills(InMemoryContentRepository repository)
    {
        foreach (var skill in repository.SpecialSkills.Values)
        {
            ValidateSpecialSkillSpeech(skill, repository);

            foreach (var effect in skill.Effects ?? [])
            {
                Ensure(BattleEffectTimingPolicy.SupportsAbility(effect),
                    $"SpecialSkill '{skill.Id}' uses unsupported hook-only effect '{effect.GetType().Name}'.");
                if (effect is CustomAbilityBattleEffectDefinition custom)
                {
                    Ensure(custom.Target is not null, $"SpecialSkill '{skill.Id}' has a custom effect without a target.");
                    ValidateBattleUnitSelector(custom.Target, $"SpecialSkill '{skill.Id}'", repository);
                }
                else
                    ValidateSharedBattleEffect(effect, $"SpecialSkill '{skill.Id}'", repository);
            }
        }
    }

    private static void ValidateSpecialSkillSpeech(
        SpecialSkillDefinition skill,
        InMemoryContentRepository repository)
    {
        if (skill.Speech is null)
        {
            return;
        }

        ValidateBattleSpeech(skill.Speech, $"SpecialSkill '{skill.Id}'");
        Ensure(skill.Speech.Speaker == BattleSpeechSpeaker.Owner,
            $"SpecialSkill '{skill.Id}' speech speaker must be owner.");
    }

    private static void ValidateBattles(InMemoryContentRepository repository)
    {
        foreach (var battle in repository.Battles.Values)
        {
            var occupiedPositions = new HashSet<GridPosition>();
            foreach (var participant in battle.Participants)
            {
                ValidateBattlePosition(
                    participant.Position,
                    occupiedPositions,
                    $"Battle '{battle.Id}' participant");
            }

            foreach (var participant in battle.RandomParticipants)
            {
                ValidateBattlePosition(
                    participant.Position,
                    occupiedPositions,
                    $"Battle '{battle.Id}' random participant");

                Ensure(participant.Tier >= 0,
                    $"Battle '{battle.Id}' random participant tier '{participant.Tier}' must be non-negative.");
                Ensure(participant.Boss || participant.Tier <= 3,
                    $"Battle '{battle.Id}' non-boss random participant tier '{participant.Tier}' must be between 0 and 3.");
                Ensure(participant.Team is 1 or 2,
                    $"Battle '{battle.Id}' random participant team '{participant.Team}' is unsupported.");
            }
        }
    }

    private static void ValidateBattlePosition(
        GridPosition position,
        HashSet<GridPosition> occupiedPositions,
        string ownerName)
    {
        Ensure(position.X >= 0 && position.X < 11 && position.Y >= 0 && position.Y < 4,
            $"{ownerName} position ({position.X}, {position.Y}) exceeds battle grid size 11x4.");
        Ensure(occupiedPositions.Add(position),
            $"{ownerName} position ({position.X}, {position.Y}) overlaps another participant.");
    }

    private static void ValidateSkillAffixes(InMemoryContentRepository repository)
    {
        foreach (var skill in repository.ExternalSkills.Values)
        {
            foreach (var affix in skill.Affixes)
            {
                ValidateSkillAffix(affix, $"ExternalSkill '{skill.Id}'", repository);
                Ensure(!affix.RequiresEquippedInternalSkill,
                    $"ExternalSkill '{skill.Id}' skill affix cannot require equipped internal skill.");
            }
        }

        foreach (var skill in repository.InternalSkills.Values)
        {
            foreach (var affix in skill.Affixes)
            {
                ValidateSkillAffix(affix, $"InternalSkill '{skill.Id}'", repository);
            }
        }
    }

    private static void ValidateSkillAffix(
        SkillAffixDefinition affix,
        string ownerName,
        InMemoryContentRepository repository)
    {
        Ensure(affix.MinimumLevel >= 1, $"{ownerName} has skill affix with invalid minimum level '{affix.MinimumLevel}'.");
        Ensure(affix.Effect is not null, $"{ownerName} has skill affix without effect.");
        Ensure(affix.Effect is not BuffLevelStatModifierAffix,
            $"{ownerName} cannot contain a buff-level modifier.");
        ValidateBattleHookAffix(affix.Effect!, ownerName, repository);
    }

    private static void ValidateBattleHookAffixes(InMemoryContentRepository repository)
    {
        foreach (var talent in repository.Talents.Values)
        {
            ValidateBattleHookAffixes(talent.Affixes, repository, $"Talent '{talent.Id}'");
            Ensure(talent.Affixes.All(static affix => affix is not BuffLevelStatModifierAffix),
                $"Talent '{talent.Id}' cannot contain a buff-level modifier.");
        }

        foreach (var buff in repository.Buffs.Values)
        {
            if (buff.BuffRules is { } rules)
            {
                Ensure(rules.Reapply is "merge" or "first" or "replace" &&
                    BuffRules.ValidAxis(rules.Level) && BuffRules.ValidAxis(rules.Duration) &&
                    rules.MaxLevel > 0 && rules.MaxDuration > 0 &&
                    rules.Clock is "timeline" or "actionStart" or "actionEnd" &&
                    (rules.IntervalTicks == null || rules.Clock == "timeline" && rules.IntervalTicks > 0) &&
                    (rules.Category == null || !string.IsNullOrWhiteSpace(rules.Category)) &&
                    (!rules.EnemiesOnly && !rules.IgnoreResistance || buff.IsDebuff) &&
                    (rules.Reapply == "merge" || rules.Level == "max" && rules.Duration == "max" && !rules.ResetClock),
                    $"Buff '{buff.Id}' has invalid buffRules.");
                Ensure(!rules.SkipCurrentAction || rules.Clock == "actionEnd" && !rules.SkipFirst,
                    $"Buff '{buff.Id}' skipCurrentAction 仅适用于行动结束且不能与 skipFirst 并用。");
                if (rules.DamageImmunity is { } origins)
                    Ensure(!buff.IsDebuff && origins.Count > 0 && origins.All(o => Enum.IsDefined(o)) &&
                        origins.Distinct().Count() == origins.Count, $"Buff '{buff.Id}' 免伤来源无效或重复。");
                foreach (var id in new[] { rules.ImmuneWhile, rules.PauseWhile })
                    Ensure(id == null || !string.IsNullOrWhiteSpace(id) && id != buff.Id && repository.Buffs.ContainsKey(id),
                        $"Buff '{buff.Id}' has invalid buffRules reference '{id}'.");
            }
            ValidateBattleHookAffixes(buff.Affixes, repository, $"Buff '{buff.Id}'");
            foreach (var affix in buff.Affixes)
            {
                Ensure(affix is BuffLevelStatModifierAffix or StatModifierAffix or SkillBonusModifierAffix or
                    WeaponBonusModifierAffix or SkillTargetingModifierAffix or TraitAffix or HookAffix,
                    $"Buff '{buff.Id}' contains unsupported affix '{affix.GetType().Name}'.");
            }
        }

        foreach (var equipment in repository.Equipments.Values)
        {
            ValidateBattleHookAffixes(equipment.Affixes, repository, $"Equipment '{equipment.Id}'");
            Ensure(equipment.Affixes.All(static affix => affix is not BuffLevelStatModifierAffix),
                $"Equipment '{equipment.Id}' cannot contain a buff-level modifier.");
        }
    }

    private static void ValidateBattleHookAffixes(
        IEnumerable<AffixDefinition> affixes,
        InMemoryContentRepository repository,
        string ownerName)
    {
        foreach (var affix in affixes)
        {
            ValidateBattleHookAffix(affix, ownerName, repository);
        }
    }

    private static void ValidateBattleHookAffix(
        AffixDefinition affix,
        string ownerName,
        InMemoryContentRepository? repository = null)
    {
        if (affix is not HookAffix hook)
        {
            return;
        }

        foreach (var key in new[] { hook.WindowKey, hook.ExclusiveGroup })
            Ensure(key == null || !string.IsNullOrWhiteSpace(key) && key.Trim() == key,
                $"{ownerName} 的 {hook.Timing} 仲裁键无效。");
        if (hook.EventRule is { } rule)
        {
            Ensure(hook.WindowKey != null && rule.Once is "source" or "owner",
                $"{ownerName} 的 eventRule 需要 windowKey 和有效的 once。");
            rule.Chain?.Validate(hook);
            Ensure(rule.UnlessBuff == null || !string.IsNullOrWhiteSpace(rule.UnlessBuff) &&
                (repository == null || repository.Buffs.ContainsKey(rule.UnlessBuff)),
                $"{ownerName} 的 unlessBuff 引用无效：{rule.UnlessBuff}。");
        }
        Ensure(hook.Timing is not (HookTiming.OnDamageResolved or HookTiming.OnKillConfirmed) || hook.EventRule != null,
            $"{ownerName} 的 {hook.Timing} 必须声明 eventRule。");
        Ensure(hook.Effects.Count > 0 || hook.EventRule?.Write != null || hook.FloatText is not null || hook.Speech is not null,
            $"{ownerName} has battle hook '{hook.Timing}' without effects, float text, or speech.");
        Ensure(Enum.IsDefined(hook.Timing), $"{ownerName} has unknown battle hook timing '{hook.Timing}'.");
        if (hook.Timing == HookTiming.BeforeSkillCost)
            BattleHookPreviewPolicy.EnsureSafe(hook);
        ValidateBattleHookFloatText(hook, ownerName);
        ValidateBattleHookSpeech(hook, ownerName);

        foreach (var condition in BattleConditionTree.Leaves(hook.Conditions))
        {
            switch (condition)
            {
                case BattleUnitCountCondition count:
                    Ensure(count.Min >= 0 && (count.Max == null || count.Max >= count.Min),
                        $"{ownerName} unit_count 需要非负人数和有效区间。");
                    ValidateBattleUnitSelector(count.Selector, ownerName, repository);
                    break;
                case BattleSuccessCountCondition history:
                    Ensure(!string.IsNullOrWhiteSpace(history.Counter) && history.Counter.Trim() == history.Counter &&
                        history.Min >= 0 && (history.Max == null || history.Max >= history.Min),
                        $"{ownerName} success_count 需要有效的计数键和非负区间。");
                    break;
                case ChanceBattleHookConditionDefinition chance:
                    Ensure(chance.Value >= 0d && chance.Value <= 1d,
                        $"{ownerName} has battle hook '{hook.Timing}' with invalid chance '{chance.Value}'.");
                    break;
                case UnitLevelChanceBattleHookConditionDefinition chance:
                    Ensure(chance.BaseValue >= 0d && chance.BaseValue <= 1d,
                        $"{ownerName} has battle hook '{hook.Timing}' with invalid base chance '{chance.BaseValue}'.");
                    Ensure(chance.ValuePerLevel >= 0d,
                        $"{ownerName} has battle hook '{hook.Timing}' with invalid chance per level '{chance.ValuePerLevel}'.");
                    Ensure(chance.MaxValue >= 0d && chance.MaxValue <= 1d,
                        $"{ownerName} has battle hook '{hook.Timing}' with invalid maximum chance '{chance.MaxValue}'.");
                    Ensure(chance.BaseValue <= chance.MaxValue,
                        $"{ownerName} has battle hook '{hook.Timing}' with base chance greater than its maximum chance.");
                    break;
                case DamagePositiveBattleHookConditionDefinition:
                    break;
                case ContextBuffIdBattleHookConditionDefinition buffCondition:
                    Ensure(buffCondition.RemovalReason == null || hook.Timing == HookTiming.OnBuffRemoved &&
                        buffCondition.RemovalReason is "expired" or "dispelled" or "replaced" or "depleted" or "sourceLost" or "ended",
                        $"{ownerName} has invalid removalReason or timing.");
                    Ensure(!string.IsNullOrWhiteSpace(buffCondition.BuffId),
                        $"{ownerName} has battle hook '{hook.Timing}' condition with empty buffId.");
                    if (repository is not null)
                    {
                        Ensure(repository.Buffs.ContainsKey(buffCondition.BuffId),
                            $"{ownerName} has battle hook '{hook.Timing}' condition referencing missing buff '{buffCondition.BuffId}'.");
                    }
                    break;
                case ContextBuffNegativeBattleHookConditionDefinition:
                    Ensure(hook.Timing is HookTiming.BeforeBuffApplied or HookTiming.OnBuffApplied or
                            HookTiming.OnBuffRemoved or HookTiming.AfterBuffRound,
                        $"{ownerName} has battle hook '{hook.Timing}' with a context buff condition outside a buff timing.");
                    break;
                case ContextUnitHpRatioBattleHookConditionDefinition hpRatioCondition:
                    Ensure(
                        hpRatioCondition.MinInclusive is not null ||
                        hpRatioCondition.MinExclusive is not null ||
                        hpRatioCondition.MaxExclusive is not null ||
                        hpRatioCondition.MaxInclusive is not null,
                        $"{ownerName} has battle hook '{hook.Timing}' hp ratio condition without bounds.");
                    if (hpRatioCondition.MinInclusive is { } minInclusive)
                    {
                        Ensure(minInclusive >= 0d && minInclusive <= 1d,
                            $"{ownerName} has battle hook '{hook.Timing}' hp ratio condition with invalid minInclusive '{minInclusive}'.");
                    }

                    if (hpRatioCondition.MinExclusive is { } minExclusive)
                    {
                        Ensure(minExclusive >= 0d && minExclusive <= 1d,
                            $"{ownerName} has battle hook '{hook.Timing}' hp ratio condition with invalid minExclusive '{minExclusive}'.");
                    }

                    if (hpRatioCondition.MaxExclusive is { } maxExclusive)
                    {
                        Ensure(maxExclusive >= 0d && maxExclusive <= 1d,
                            $"{ownerName} has battle hook '{hook.Timing}' hp ratio condition with invalid maxExclusive '{maxExclusive}'.");
                    }

                    if (hpRatioCondition.MaxInclusive is { } maxInclusive)
                    {
                        Ensure(maxInclusive >= 0d && maxInclusive <= 1d,
                            $"{ownerName} has battle hook '{hook.Timing}' hp ratio condition with invalid maxInclusive '{maxInclusive}'.");
                    }

                    var lowerBound = hpRatioCondition.MinInclusive ?? hpRatioCondition.MinExclusive;
                    var upperBound = hpRatioCondition.MaxExclusive ?? hpRatioCondition.MaxInclusive;
                    if (lowerBound is { } min && upperBound is { } max)
                    {
                        Ensure(min < max,
                            $"{ownerName} has battle hook '{hook.Timing}' hp ratio condition with invalid range '{min}'..'{max}'.");
                    }

                    break;
                case ContextUnitEffectiveTalentBattleHookConditionDefinition talentCondition:
                    Ensure(talentCondition.TalentIds.Count > 0,
                        $"{ownerName} has battle hook '{hook.Timing}' effective talent condition without talentIds.");
                    foreach (var talentId in talentCondition.TalentIds)
                    {
                        Ensure(!string.IsNullOrWhiteSpace(talentId),
                            $"{ownerName} has battle hook '{hook.Timing}' effective talent condition with empty talent id.");
                        if (repository is not null)
                        {
                            Ensure(repository.Talents.ContainsKey(talentId),
                                $"{ownerName} has battle hook '{hook.Timing}' effective talent condition referencing missing talent '{talentId}'.");
                        }
                    }

                    break;
                case ContextUnitEquippedInternalSkillBattleHookConditionDefinition internalSkillCondition:
                    Ensure(internalSkillCondition.InternalSkillIds.Count > 0,
                        $"{ownerName} has battle hook '{hook.Timing}' equipped internal skill condition without internalSkillIds.");
                    if (repository is not null)
                    {
                        foreach (var internalSkillId in internalSkillCondition.InternalSkillIds)
                        {
                            Ensure(!string.IsNullOrWhiteSpace(internalSkillId),
                                $"{ownerName} has battle hook '{hook.Timing}' equipped internal skill condition with empty skill id.");
                            Ensure(repository.InternalSkills.ContainsKey(internalSkillId),
                                $"{ownerName} has battle hook '{hook.Timing}' equipped internal skill condition referencing missing internal skill '{internalSkillId}'.");
                        }
                    }
                    break;
                case ContextUnitRelationBattleHookConditionDefinition:
                    break;
                case ContextUnitGenderBattleHookConditionDefinition genderCondition:
                    Ensure(genderCondition.Genders.Count > 0,
                        $"{ownerName} has battle hook '{hook.Timing}' unit gender condition without genders.");
                    break;
                case ContextHitStateBattleHookConditionDefinition hit:
                    Ensure(hook.Timing == HookTiming.BeforeHitResolved,
                        $"{ownerName} has context_hit_state outside BeforeHitResolved.");
                    Ensure(Enum.IsDefined(hit.State), $"{ownerName} has invalid context_hit_state '{hit.State}'.");
                    var roles = hook.Conditions.OfType<ContextUnitRoleBattleHookConditionDefinition>();
                    Ensure(hit.State != BattleHitState.Hit ||
                        (roles.Any(role => role.Role == BattleHookContextUnitRole.Target) &&
                        !roles.Any(role => role.Role == BattleHookContextUnitRole.Source)),
                        $"{ownerName} cannot require a confirmed source hit in BeforeHitResolved; use OnHitConfirmed.");
                    break;
                case ContextUnitRoleBattleHookConditionDefinition:
                    break;
                case ContextSkillSourceIdBattleHookConditionDefinition sourceSkillCondition:
                    Ensure(sourceSkillCondition.SourceSkillIds.Count > 0,
                        $"{ownerName} has battle hook '{hook.Timing}' source skill condition without sourceSkillIds.");
                    foreach (var sourceSkillId in sourceSkillCondition.SourceSkillIds)
                    {
                        Ensure(!string.IsNullOrWhiteSpace(sourceSkillId),
                            $"{ownerName} has battle hook '{hook.Timing}' source skill condition with empty source skill id.");
                        if (repository is not null)
                        {
                            Ensure(
                                repository.ExternalSkills.ContainsKey(sourceSkillId) ||
                                repository.InternalSkills.ContainsKey(sourceSkillId) ||
                                repository.SpecialSkills.ContainsKey(sourceSkillId),
                                $"{ownerName} has battle hook '{hook.Timing}' source skill condition referencing missing source skill '{sourceSkillId}'.");
                        }
                    }
                    break;
                case ContextSkillNameEqualsBattleHookConditionDefinition skillNameEqualsCondition:
                    Ensure(skillNameEqualsCondition.Values.Count > 0,
                        $"{ownerName} has battle hook '{hook.Timing}' skill name equals condition without values.");
                    foreach (var value in skillNameEqualsCondition.Values)
                    {
                        Ensure(!string.IsNullOrWhiteSpace(value),
                            $"{ownerName} has battle hook '{hook.Timing}' skill name equals condition with empty value.");
                    }
                    break;
                case ContextSkillNameContainsBattleHookConditionDefinition skillNameCondition:
                    Ensure(skillNameCondition.Values.Count > 0,
                        $"{ownerName} has battle hook '{hook.Timing}' skill name condition without values.");
                    foreach (var value in skillNameCondition.Values)
                    {
                        Ensure(!string.IsNullOrWhiteSpace(value),
                            $"{ownerName} has battle hook '{hook.Timing}' skill name condition with empty value.");
                    }
                    break;
                case ContextSkillKindBattleHookConditionDefinition skillKindCondition:
                    Ensure(skillKindCondition.Kinds.Count > 0,
                        $"{ownerName} has battle hook '{hook.Timing}' skill kind condition without kinds.");
                    break;
                case ContextSkillWeaponTypeBattleHookConditionDefinition skillWeaponTypeCondition:
                    Ensure(skillWeaponTypeCondition.WeaponTypes.Count > 0,
                        $"{ownerName} has battle hook '{hook.Timing}' skill weapon type condition without weaponTypes.");
                    foreach (var weaponType in skillWeaponTypeCondition.WeaponTypes)
                    {
                        Ensure(weaponType != WeaponType.Unknown,
                            $"{ownerName} has battle hook '{hook.Timing}' skill weapon type condition with unknown weapon type.");
                    }
                    break;
                case ContextRecoveryKindBattleHookConditionDefinition:
                    break;
                default:
                    throw new InvalidOperationException($"{ownerName} has unsupported battle hook condition '{condition.GetType().Name}'.");
            }
        }

        if (hook.Timing == HookTiming.BeforeLethalDamage)
            Ensure(hook.Effects is [LethalGuardEffect], $"{ownerName} BeforeLethalDamage 只允许致命保护。");
        if (hook.Timing == HookTiming.AfterDefeat)
            Ensure(hook.Effects is [ReviveEffect { Pick: 1 }], $"{ownerName} AfterDefeat 只允许本人复起。");
        hook.Continuation?.Validate(hook);
        foreach (var effect in hook.Continuation is { } branch
            ? hook.Effects.Concat(branch.FollowUps()) : hook.Effects)
        {
            ValidateBattleHookEffectTiming(hook.Timing, effect, ownerName);
            switch (effect)
            {
                case ModifyDamageBattleHookEffectDefinition:
                case ModifyMpCostBattleHookEffectDefinition:
                case ModifyRecoveryBattleHookEffectDefinition:
                    break;
                case ModifyDamageContextBattleHookEffectDefinition modifyDamageContext:
                    ValidateModifyDamageContextEffect(modifyDamageContext, $"{ownerName} battle hook '{hook.Timing}'");
                    break;
                case ModifyLifestealBattleHookEffectDefinition modifyLifesteal:
                    Ensure(double.IsFinite(modifyLifesteal.Factor),
                        $"{ownerName} has battle hook '{hook.Timing}' with invalid lifesteal factor '{modifyLifesteal.Factor}'.");
                    Ensure(double.IsFinite(modifyLifesteal.FactorPerUnitLevel),
                        $"{ownerName} has battle hook '{hook.Timing}' with invalid lifesteal factor per unit level '{modifyLifesteal.FactorPerUnitLevel}'.");
                    break;
                case StrengthenContextBuffBattleHookEffectDefinition strengthenBuff:
                    Ensure(strengthenBuff.LevelDelta >= 0,
                        $"{ownerName} has battle hook '{hook.Timing}' with invalid buff level delta '{strengthenBuff.LevelDelta}'.");
                    Ensure(strengthenBuff.TurnDelta >= 0,
                        $"{ownerName} has battle hook '{hook.Timing}' with invalid buff turn delta '{strengthenBuff.TurnDelta}'.");
                    break;
                case ApplyBuffBattleEffectDefinition:
                case RemoveBuffBattleEffectDefinition:
                case RemoveNegativeBuffsBattleEffectDefinition:
                case RemovePositiveBuffsBattleEffectDefinition:
                case RemoveContextBuffBattleEffectDefinition:
                case AddRageBattleEffectDefinition:
                case SetRageBattleEffectDefinition:
                case AddActionGaugeBattleEffectDefinition:
                case SetActionGaugeBattleEffectDefinition:
                case AddHpBattleEffectDefinition:
                case AddMpBattleEffectDefinition:
                case CancelHitBattleHookEffectDefinition:
                case SetHitSuccessBattleHookEffectDefinition:
                case ExtraStrikeBattleHookEffectDefinition:
                    ValidateSharedBattleEffect(effect, $"{ownerName} battle hook '{hook.Timing}'", repository);
                    break;
                case LethalGuardEffect guard:
                    ValidateGuard(guard, hook, ownerName, repository);
                    break;
                case MarkDefeatEffect:
                    Ensure(hook.Effects.Count == 1 && hook.Continuation == null && hook.EventRule?.Write == null &&
                        hook.ExclusiveGroup == null && hook.FloatText == null && hook.Speech == null,
                        $"{ownerName} mark_defeat 只能单独标记，不能宣告接管。");
                    break;
                case ReviveEffect revive:
                    Ensure(hook.Effects is [ReviveEffect] && hook.Continuation != null && hook.Continuation.Minimum == 1 &&
                        hook.EventRule?.Chain == null && (revive.Placement == "original" ||
                            hook.Timing is HookTiming.OnHitConfirmed or HookTiming.AfterSkillCast),
                        $"{ownerName} revive 需要独立主效果和成功后继配置；指定格仅适用于施放时机。");
                    ValidateRevive(revive, ownerName, repository);
                    break;
                case SettlementEffect settlement:
                    Ensure(hook.Effects.Count == 1 && hook.Continuation != null && hook.Effects[0] == effect,
                        $"{ownerName} 结算效果需要一个主效果和 continuation。");
                    ValidateSettlement(settlement, ownerName, repository);
                    break;
                case InterceptHpEffect:
                    Ensure(hook.Continuation != null && hook.Effects.Count == 1 && effect == hook.Effects[0],
                        $"{ownerName} intercept_hp 需要单一主效果和 continuation。");
                    break;
                case NotifyFormEffect notice:
                    Ensure(notice.Index >= 0 && hook.Effects is [InterceptHpEffect] &&
                        hook.Continuation?.OnSuccess.Contains(notice) == true,
                        $"{ownerName} notify_form 仅允许作为血线干预成功后继并使用非负索引。");
                    break;
                case CooldownEffect cooldown:
                    Ensure(cooldown.IsValid() && hook.Effects is [CooldownEffect] && hook.Continuation != null &&
                        hook.Continuation.Minimum == 1 && hook.EventRule?.Chain == null &&
                        (cooldown.Scope != "selected" ||
                            hook.Timing is HookTiming.OnKillConfirmed or HookTiming.OnHitConfirmed or HookTiming.AfterSkillCast),
                        $"{ownerName} reduce_cooldown 需要独立主效果、成功分支、有效范围和正扣减量。");
                    if (repository != null && cooldown.Skill is { } skillId)
                        Ensure(repository.ExternalSkills.ContainsKey(skillId) || repository.SpecialSkills.ContainsKey(skillId) ||
                            repository.ExternalSkills.Values.SelectMany(s => s.FormSkills).Any(f => f.Id == skillId) ||
                            repository.InternalSkills.Values.SelectMany(s => s.FormSkills).Any(f => f.Id == skillId),
                            $"{ownerName} 的冷却招式不存在：{skillId}。");
                    if (repository != null && cooldown.Group is { } group)
                        Ensure(repository.Characters.Values.Any(r => r.Rules?.Budgets.Values.Any(b => b.Group == group) == true),
                            $"{ownerName} 的冷却组不存在：{group}。");
                    break;
                case ReactionStrikeBattleEffectDefinition reaction:
                    Ensure(hook.EventRule?.Chain != null && hook.Continuation != null,
                        $"{ownerName} reaction_strike 需要 eventRule.chain 与 continuation。");
                    Ensure(double.IsFinite(reaction.Factor) && reaction.Factor > 0,
                        $"{ownerName} reaction_strike 的 factor 必须为正且有限。");
                    break;
                case CustomBattleEffectDefinition:
                    break;
                case GrantScopedBattleEffectDefinition grant:
                    Ensure(hook.Timing == HookTiming.OnBattleStart,
                        $"{ownerName} can only grant scoped effects during '{HookTiming.OnBattleStart}'.");
                    Ensure(repository is not null && repository.ScopedBattleEffects.ContainsKey(grant.EffectId),
                        $"{ownerName} references missing scoped battle effect '{grant.EffectId}'.");
                    break;
                default:
                    throw new InvalidOperationException($"{ownerName} has unsupported battle hook effect '{effect.GetType().Name}'.");
            }
        }
    }

    private static void ValidateGuard(LethalGuardEffect guard, HookAffix hook, string owner,
        InMemoryContentRepository? repository)
    {
        bool post = hook.Timing == HookTiming.BeforeDefeated;
        Ensure(hook.Effects.Count == 1 && hook.EventRule?.Chain == null &&
            !string.IsNullOrWhiteSpace(guard.Id) && guard.Id.Trim() == guard.Id &&
            (post ? guard.Mode is "recover" or "write" : guard.Mode == "limit") &&
            guard.Hp is not <= 0 && guard.HpRate is not (< 1 or > 10000) &&
            (guard.Hp == null || guard.HpRate == null) &&
            guard.Below is not (< 1 or > 10000) && guard.Chance is >= 0 and <= 1 &&
            guard.Rage is not (< 0 or > BattleUnit.MaxRage) && guard.MpRate is >= 0 and <= 10000 &&
            guard.MpCost >= 0 && guard.MpPerDamage >= 0 &&
            (guard.Origin == null || Enum.IsDefined(guard.Origin.Value)) &&
            (guard.LimitCost == null && guard.MaxMpRateCost == 0 ||
                post && guard.LimitCost is "hp" or "mp" && guard.MaxMpRateCost is > 0 and <= 10000) &&
            (guard.FirstWithTalent == null || !string.IsNullOrWhiteSpace(guard.FirstWithTalent) &&
                (repository == null || repository.Talents.ContainsKey(guard.FirstWithTalent))) &&
            (guard.BlockedByBuff == null || !string.IsNullOrWhiteSpace(guard.BlockedByBuff) &&
                (repository == null || repository.Buffs.ContainsKey(guard.BlockedByBuff))),
            $"{owner} 的 lethal_guard 数值、资格或时机无效。");
        if (guard.RequiredBuff is { } grant)
        {
            Ensure(hook.Timing == HookTiming.BeforeLethalDamage && hook.Continuation is { CheckOnly: true } &&
                !string.IsNullOrWhiteSpace(grant.BuffId) && grant.Duration > 0 && grant.Level > 0 &&
                guard.MpRate == 0 && guard.Rage == null &&
                (repository == null || repository.Buffs.TryGetValue(grant.BuffId, out var buff) &&
                    !buff.IsDebuff && buff.Affixes.Count == 0 &&
                    buff.BuffRules is { DamageImmunity.Count: > 0, Reapply: not "renew" } policy &&
                    policy.MaxLevel >= grant.Level && policy.MaxDuration >= grant.Duration),
                $"{owner} requiredBuff 需要最终限伤、checkOnly、有效的纯免伤增益及足够的等级和持续上限。");
        }
        Ensure(guard.Continue
            ? guard.Mode == "write" && hook.Continuation == null && guard.FirstWithTalent == null &&
                guard.MpCost == 0 && guard.MpPerDamage == 0 && guard.MpRate == 0 && guard.Rage == null &&
                guard.LimitCost == null && hook.EventRule?.Write == null && hook.ExclusiveGroup == null &&
                hook.FloatText == null && hook.Speech == null
            : hook.Continuation != null,
            $"{owner} lethal_guard 接管须有 continuation；仅写血继续不得收费、计次或发成功反馈。");
    }

    private static void ValidateRevive(ReviveEffect rule, string owner, InMemoryContentRepository? repository)
    {
        bool Talent(string? key) => key == null || !string.IsNullOrWhiteSpace(key) &&
            (repository == null || repository.Talents.ContainsKey(key));
        Ensure(rule.HpRate is >= 1 and <= 10000 && rule.MpRate is >= 0 and <= 10000 &&
            rule.Rage is >= 0 and <= BattleUnit.MaxRage && rule.Pick >= -1 &&
            rule.Placement is "original" or "center" or "preferCenter" &&
            !(rule.Placement == "center" && rule.Pick == -1) &&
            Talent(rule.RequireTalent) && Talent(rule.ExcludeTalent) &&
            (!rule.PreferRequired || rule.RequireTalent != null && rule.ExcludeTalent != null),
            $"{owner} 的 revive 比例、筛选或落点配置无效。");
    }

    private static void ValidateSettlement(SettlementEffect flow, string owner, InMemoryContentRepository? repository)
    {
        void Check(bool valid, string field) => Ensure(valid, $"{owner} 伤害结算 {field} 配置无效。");
        static bool Ratio(double n) => n is >= 0 and <= 1;
        static bool Positive(double n) => n > 0 && double.IsFinite(n);
        bool Talent(string? key) => key == null || !string.IsNullOrWhiteSpace(key) &&
            (repository == null || repository.Talents.ContainsKey(key));
        bool Buff(string key) => !string.IsNullOrWhiteSpace(key) &&
            (repository == null || repository.Buffs.TryGetValue(key, out var buff) && !buff.IsDebuff);
        void CheckAmount(FlowAmount amount)
        {
            Check(amount.Basis is "actual" or "requested" or "incoming" or "dealt" or "energy" or
                "targetMp" or "targetMaxMp" or "targetMaxHp" or "sourceMaxHp" or "sourceMaxMp" or "fixed", "basis");
            Check(Positive(amount.Rate) && amount.Rate <= int.MaxValue && amount.Cap is not <= 0 &&
                (amount.SourceMpCap == null || Ratio(amount.SourceMpCap.Value)) && Talent(amount.DoubleIfLearned), "amount");
            if (amount.Contest is not { } c) return;
            Check(Enum.IsDefined(c.Attack) && Enum.IsDefined(c.Defence) && c.Spread > 0 &&
                Ratio(c.Low) && Ratio(c.High) && c.Low <= c.High &&
                (c.BehindLow == null && c.BehindHigh == null ||
                    c.BehindLow is double low && c.BehindHigh is double high && Ratio(low) && Ratio(high) && low <= high),
                "contest");
        }

        switch (flow)
        {
            case RouteDamageEffect r:
                Check(r.Mode is "share" or "transfer" && r.Rate > 0 && Ratio(r.Rate) && r.Cap is not <= 0 &&
                    r.MinimumAllies > 0 && Ratio(r.Threshold) && r.Remainder is "primary" or "first" or "discard",
                    "route_damage");
                var from = r.Target is FilteredBattleUnitSelectorDefinition f ? f.From : r.Target;
                Check(from is AllAlliesBattleUnitSelectorDefinition { IncludeSelf: false } or
                    NearbyAlliesBattleUnitSelectorDefinition { IncludeSelf: false }, "target");
                ValidateBattleUnitSelector(r.Target, owner, repository);
                break;
            case AbsorbDamageEffect a:
                Check(Ratio(a.Rate) && a.Rate > 0 && Positive(a.PerUnit) && a.Cap is not <= 0 &&
                    a.CostRounding is "floor" or "ceil" && Ratio(a.AboveMpRatio) &&
                    (a.BuffId == null ? !a.ScaleByMaxMp && a.CostRounding == "ceil"
                        : Buff(a.BuffId) && a.AboveMpRatio == 0 && (!a.ScaleByMaxMp || Ratio(a.PerUnit))), "absorb_damage");
                break;
            case ResourceFlowEffect x:
                bool limit = x.Mode is "limit" or "lower";
                Check(x.TransferMpCost == 0 || x.TransferMpCost > 0 && x.Mode == "drain", "transferMpCost");
                Check(x.Resource is "hp" or "mp" && (limit || x.Mode == "recover" ||
                    x.Resource == "mp" && x.Mode is "drain" or "siphon") && x.Amount != null &&
                    x.Range is not <= 0 && (x.ExtendWith == null || x.Range != null && Talent(x.ExtendWith)),
                    "resource_flow");
                Check((!x.Permanent || limit) && (!x.ScaleCurrent || limit) &&
                    (!x.FitReceiver || x.Mode is "drain" or "siphon") &&
                    (x.Floor == null || (limit || x.Mode == "siphon") && x.Floor >= (x.Resource == "hp" ? 1 : 0)),
                    "limit");
                CheckAmount(x.Amount!);
                if (x.Extra != null)
                {
                    Check(x.Mode == "siphon", "extra");
                    CheckAmount(x.Extra);
                }
                if (x.Shield is { } shield)
                    Check(x.Mode == "recover" && Buff(shield.BuffId) && Positive(shield.PerLevel) && shield.Turns > 0 &&
                        (!shield.ScaleByMaxMp || Ratio(shield.PerLevel)), "shield");
                break;
        }
    }

    private static void ValidateBattleHookEffectTiming(
        HookTiming timing,
        BattleEffectDefinition effect,
        string ownerName)
    {
        var supported = BattleEffectTimingPolicy.Supports(timing, effect);

        Ensure(supported,
            $"{ownerName} battle hook '{timing}' does not support effect '{effect.GetType().Name}'.");
    }

    private static void ValidateModifyDamageContextEffect(
        ModifyDamageContextBattleHookEffectDefinition effect,
        string ownerName)
    {
        var hasRange = effect.DeltaMin is not null || effect.DeltaMax is not null;
        if (effect.DeltaPowerBasePerBuffLevel is { } powerBase)
        {
            Ensure(powerBase > 0d,
                $"{ownerName} modify_damage_context effect has invalid deltaPowerBasePerBuffLevel '{powerBase}'.");
        }

        if (!hasRange)
        {
            return;
        }

        Ensure(effect.DeltaMin is not null && effect.DeltaMax is not null,
            $"{ownerName} modify_damage_context effect must provide both deltaMin and deltaMax.");
        Ensure(Math.Abs(effect.Delta) <= double.Epsilon,
            $"{ownerName} modify_damage_context effect cannot combine delta with deltaMin/deltaMax.");
        Ensure(effect.DeltaMin <= effect.DeltaMax,
            $"{ownerName} modify_damage_context effect has invalid range '{effect.DeltaMin}'..'{effect.DeltaMax}'.");
    }

    private static void ValidateSharedBattleEffect(
        BattleEffectDefinition effect,
        string ownerName,
        InMemoryContentRepository? repository)
    {
        switch (effect)
        {
            case ReviveEffect revive:
                ValidateRevive(revive, ownerName, repository);
                break;
            case ApplyBuffBattleEffectDefinition applyBuff:
                Ensure(applyBuff.ReapplyBuff == null || !string.IsNullOrWhiteSpace(applyBuff.BuffId) &&
                    applyBuff.ReapplyBuff is "first" or "replace" or "renew" &&
                    (repository == null || repository.Buffs.TryGetValue(applyBuff.BuffId, out var configured) && configured.BuffRules != null),
                    $"{ownerName} has invalid reapplyBuff or a target without buffRules.");
                Ensure(applyBuff.Target is not null, $"{ownerName} apply_buff effect is missing target.");
                Ensure(!string.IsNullOrWhiteSpace(applyBuff.BuffId), $"{ownerName} apply_buff effect is missing buffId.");
                if (repository is not null)
                {
                    Ensure(repository.Buffs.ContainsKey(applyBuff.BuffId), $"{ownerName} references missing buff '{applyBuff.BuffId}'.");
                }
                Ensure(applyBuff.Level >= 0, $"{ownerName} apply_buff effect has invalid level '{applyBuff.Level}'.");
                Ensure(applyBuff.Duration >= 1, $"{ownerName} apply_buff effect has invalid duration '{applyBuff.Duration}'.");
                Ensure(applyBuff.Chance is >= 0 and <= 100, $"{ownerName} apply_buff effect has invalid chance '{applyBuff.Chance}'.");
                ValidateBattleUnitSelector(applyBuff.Target!, ownerName, repository);
                break;
            case RemoveBuffBattleEffectDefinition removeBuff:
                Ensure(removeBuff.DispelFilter?.Valid != false, $"{ownerName} has invalid dispelFilter.");
                Ensure(removeBuff.Target is not null, $"{ownerName} remove_buff effect is missing target.");
                Ensure(!string.IsNullOrWhiteSpace(removeBuff.BuffId), $"{ownerName} remove_buff effect is missing buffId.");
                if (repository is not null)
                {
                    Ensure(repository.Buffs.ContainsKey(removeBuff.BuffId), $"{ownerName} references missing buff '{removeBuff.BuffId}'.");
                }
                ValidateBattleUnitSelector(removeBuff.Target!, ownerName, repository);
                break;
            case RemoveNegativeBuffsBattleEffectDefinition removeNegativeBuffs:
                Ensure(removeNegativeBuffs.DispelFilter?.Valid != false, $"{ownerName} has invalid dispelFilter.");
                Ensure(removeNegativeBuffs.Target is not null, $"{ownerName} remove_negative_buffs effect is missing target.");
                ValidateBattleUnitSelector(removeNegativeBuffs.Target!, ownerName, repository);
                break;
            case RemovePositiveBuffsBattleEffectDefinition removePositiveBuffs:
                Ensure(removePositiveBuffs.DispelFilter?.Valid != false, $"{ownerName} has invalid dispelFilter.");
                Ensure(removePositiveBuffs.Target is not null, $"{ownerName} remove_positive_buffs effect is missing target.");
                ValidateBattleUnitSelector(removePositiveBuffs.Target!, ownerName, repository);
                break;
            case RemoveContextBuffBattleEffectDefinition:
                break;
            case AddRageBattleEffectDefinition addRage:
                Ensure(addRage.Target is not null, $"{ownerName} add_rage effect is missing target.");
                Ensure(addRage.Value >= 0, $"{ownerName} add_rage effect has invalid value '{addRage.Value}'.");
                ValidateBattleUnitSelector(addRage.Target!, ownerName, repository);
                break;
            case SetRageBattleEffectDefinition setRage:
                Ensure(setRage.Target is not null, $"{ownerName} set_rage effect is missing target.");
                Ensure(setRage.Value >= 0 && setRage.Value <= BattleUnit.MaxRage,
                    $"{ownerName} set_rage effect has invalid value '{setRage.Value}'.");
                ValidateBattleUnitSelector(setRage.Target!, ownerName, repository);
                break;
            case AddActionGaugeBattleEffectDefinition addActionGauge:
                Ensure(addActionGauge.Target is not null, $"{ownerName} add_action_gauge effect is missing target.");
                ValidateBattleUnitSelector(addActionGauge.Target!, ownerName, repository);
                break;
            case SetActionGaugeBattleEffectDefinition setActionGauge:
                Ensure(setActionGauge.Target is not null, $"{ownerName} set_action_gauge effect is missing target.");
                Ensure(setActionGauge.Value >= 0, $"{ownerName} set_action_gauge effect has invalid value '{setActionGauge.Value}'.");
                ValidateBattleUnitSelector(setActionGauge.Target!, ownerName, repository);
                break;
            case AddHpBattleEffectDefinition addHp:
                Ensure(addHp.Target is not null, $"{ownerName} add_hp effect is missing target.");
                Ensure(addHp.Value >= 0, $"{ownerName} add_hp effect has invalid value '{addHp.Value}'.");
                ValidateBattleUnitSelector(addHp.Target!, ownerName, repository);
                break;
            case AddMpBattleEffectDefinition addMp:
                Ensure(addMp.Target is not null, $"{ownerName} add_mp effect is missing target.");
                Ensure(addMp.Value >= 0, $"{ownerName} add_mp effect has invalid value '{addMp.Value}'.");
                ValidateBattleUnitSelector(addMp.Target!, ownerName, repository);
                break;
            case CancelHitBattleHookEffectDefinition:
            case SetHitSuccessBattleHookEffectDefinition:
                break;
            case ExtraStrikeBattleHookEffectDefinition extraStrike:
                Ensure(extraStrike.Target is not null, $"{ownerName} extra_strike effect is missing target.");
                Ensure(extraStrike.Chance >= 0d && extraStrike.Chance <= 100d,
                    $"{ownerName} extra_strike effect has invalid chance '{extraStrike.Chance}'.");
                Ensure(extraStrike.ChancePerBuffLevel >= 0d,
                    $"{ownerName} extra_strike effect has invalid chancePerBuffLevel '{extraStrike.ChancePerBuffLevel}'.");
                var damageFactors = extraStrike.DamageFactors;
                Ensure(damageFactors is { Count: > 0 },
                    $"{ownerName} extra_strike effect must provide at least one damage factor.");
                foreach (var damageFactor in damageFactors)
                {
                    Ensure(damageFactor > 0d,
                        $"{ownerName} extra_strike effect has invalid damage factor '{damageFactor}'.");
                }
                ValidateBattleUnitSelector(extraStrike.Target!, ownerName, repository);
                break;
            default:
                throw new InvalidOperationException($"{ownerName} has unsupported shared battle effect '{effect.GetType().Name}'.");
        }
    }

    private static void ValidateBattleHookSpeech(HookAffix hook, string ownerName)
    {
        if (hook.Speech is null)
        {
            return;
        }

        ValidateBattleSpeech(hook.Speech, $"{ownerName} battle hook '{hook.Timing}'");
    }

    private static void ValidateBattleHookFloatText(HookAffix hook, string ownerName)
    {
        if (hook.FloatText is null)
        {
            return;
        }

        Ensure(!string.IsNullOrWhiteSpace(hook.FloatText.Text),
            $"{ownerName} battle hook '{hook.Timing}' has empty float text.");
    }

    private static void ValidateBattleSpeech(BattleSpeechDefinition speech, string ownerName)
    {
        Ensure(speech.Lines is { Count: > 0 },
            $"{ownerName} speech without lines.");
        Ensure(speech.Chance >= 0d && speech.Chance <= 1d,
            $"{ownerName} speech with invalid chance '{speech.Chance}'.");

        foreach (var line in speech.Lines)
        {
            Ensure(!string.IsNullOrWhiteSpace(line),
                $"{ownerName} speech with empty line.");
        }
    }

    private static void ValidateBattleUnitSelector(
        BattleUnitSelectorDefinition selector,
        string ownerName,
        InMemoryContentRepository? repository)
    {
        var scope = ownerName;
        Ensure(selector != null, $"{scope} 需要目标选择器。");
        switch (selector)
        {
            case FilteredBattleUnitSelectorDefinition filter:
                Ensure(filter.From != null && filter.From is not FilteredBattleUnitSelectorDefinition &&
                    filter.Order is "battle" or "lowest_hp" or "lowest_mp" &&
                    filter.Limit is not <= 0 && filter.HpBelow is null or (> 0 and <= 1) &&
                    filter.MinMp is not < 0, $"{scope} filtered_units 来源、排序、人数或阈值无效。");
                ValidateBattleUnitSelector(filter.From, ownerName, repository);
                if (filter.ForItem != null)
                {
                    Ensure(repository != null && repository.Items.TryGetValue(filter.ForItem, out var item) &&
                        item.UseEffects.Count > 0, $"{scope} filtered_units 未找到可用物品 {filter.ForItem}。");
                    filter.BindItem(repository.Items[filter.ForItem]);
                }
                foreach (var requirement in new[] { filter.Requires, filter.Excludes })
                    if (requirement != null)
                        Ensure(repository != null && FoundationLoader.ValidSource(requirement, repository) &&
                            (requirement.Kind != "mark" || repository.FoundationMarks?.Contains(requirement.Id) == true),
                            $"{scope} filtered_units 资格引用无效：{requirement}。");
                break;
            case SelfBattleUnitSelectorDefinition:
            case SourceBattleUnitSelectorDefinition:
            case TargetBattleUnitSelectorDefinition:
            case AllUnitsBattleUnitSelectorDefinition:
            case AllAlliesBattleUnitSelectorDefinition:
            case AllEnemiesBattleUnitSelectorDefinition:
                break;
            case NearbyAlliesBattleUnitSelectorDefinition nearbyAllies:
                Ensure(nearbyAllies.Radius >= 0,
                    $"{scope} nearby_allies selector has invalid radius '{nearbyAllies.Radius}'.");
                break;
            case NearbyEnemiesBattleUnitSelectorDefinition nearbyEnemies:
                Ensure(nearbyEnemies.Radius >= 0,
                    $"{scope} nearby_enemies selector has invalid radius '{nearbyEnemies.Radius}'.");
                break;
            case ExplicitUnitsBattleUnitSelectorDefinition:
                throw new InvalidOperationException($"{scope} cannot use explicit_units outside a scoped effect.");
            default:
                throw new InvalidOperationException($"{scope} has unsupported battle target selector '{selector.GetType().Name}'.");
        }
    }

    private static void ValidateItemReferences(InMemoryContentRepository repository)
    {
        var buffIds = repository.Buffs.Keys.ToHashSet(StringComparer.Ordinal);
        var externalSkillIds = repository.ExternalSkills.Keys.ToHashSet(StringComparer.Ordinal);
        var internalSkillIds = repository.InternalSkills.Keys.ToHashSet(StringComparer.Ordinal);
        var specialSkillIds = repository.SpecialSkills.Keys.ToHashSet(StringComparer.Ordinal);
        var talentIds = repository.Talents.Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var item in repository.Items.Values)
        {
            foreach (var requirement in item.Requirements ?? [])
            {
                switch (requirement)
                {
                    case TalentItemRequirementDefinition talentRequirement:
                        Ensure(!string.IsNullOrWhiteSpace(talentRequirement.TalentId), $"Item '{item.Id}' talent requirement is missing talentId.");
                        Ensure(talentIds.Contains(talentRequirement.TalentId), $"Item '{item.Id}' references missing talent '{talentRequirement.TalentId}'.");
                        break;

                    case StatItemRequirementDefinition:
                        break;

                    case GenderItemRequirementDefinition genderRequirement:
                        Ensure(genderRequirement.Genders is { Count: > 0 },
                            $"Item '{item.Id}' gender requirement has no allowed genders.");
                        Ensure(genderRequirement.Genders!.All(Enum.IsDefined),
                            $"Item '{item.Id}' gender requirement contains an invalid gender.");
                        Ensure(genderRequirement.Genders.Distinct().Count() == genderRequirement.Genders.Count,
                            $"Item '{item.Id}' gender requirement contains duplicate genders.");
                        break;
                }
            }

            foreach (var useEffect in item.UseEffects ?? [])
            {
                switch (useEffect)
                {
                    case AddBuffItemUseEffectDefinition addBuff:
                        Ensure(!string.IsNullOrWhiteSpace(addBuff.BuffId), $"Item '{item.Id}' add_buff effect is missing buffId.");
                        Ensure(buffIds.Contains(addBuff.BuffId), $"Item '{item.Id}' references missing buff '{addBuff.BuffId}'.");
                        Ensure(addBuff.Level >= 0, $"Item '{item.Id}' add_buff effect has invalid level '{addBuff.Level}'.");
                        Ensure(addBuff.Duration >= 1, $"Item '{item.Id}' add_buff effect has invalid duration '{addBuff.Duration}'.");
                        break;

                    case DetoxifyItemUseEffectDefinition detoxify:
                        Ensure(detoxify.Values is { Count: 2 },
                            $"Item '{item.Id}' detoxify effect must contain exactly two values.");
                        Ensure(detoxify.Values!.All(static value => value >= 0),
                            $"Item '{item.Id}' detoxify effect contains a negative reduction.");
                        Ensure(detoxify.Values!.Any(static value => value > 0),
                            $"Item '{item.Id}' detoxify effect must contain a positive reduction.");
                        break;

                    case GrantExternalSkillItemUseEffectDefinition externalSkill:
                        Ensure(!string.IsNullOrWhiteSpace(externalSkill.SkillId), $"Item '{item.Id}' external_skill effect is missing skillId.");
                        Ensure(externalSkillIds.Contains(externalSkill.SkillId), $"Item '{item.Id}' references missing external skill '{externalSkill.SkillId}'.");
                        Ensure(externalSkill.Level is null or >= 1, $"Item '{item.Id}' external_skill effect has invalid level '{externalSkill.Level}'.");
                        break;

                    case GrantInternalSkillItemUseEffectDefinition internalSkill:
                        Ensure(!string.IsNullOrWhiteSpace(internalSkill.SkillId), $"Item '{item.Id}' internal_skill effect is missing skillId.");
                        Ensure(internalSkillIds.Contains(internalSkill.SkillId), $"Item '{item.Id}' references missing internal skill '{internalSkill.SkillId}'.");
                        Ensure(internalSkill.Level is null or >= 1, $"Item '{item.Id}' internal_skill effect has invalid level '{internalSkill.Level}'.");
                        break;

                    case GrantSpecialSkillItemUseEffectDefinition specialSkill:
                        Ensure(!string.IsNullOrWhiteSpace(specialSkill.SkillId), $"Item '{item.Id}' special_skill effect is missing skillId.");
                        Ensure(specialSkillIds.Contains(specialSkill.SkillId), $"Item '{item.Id}' references missing special skill '{specialSkill.SkillId}'.");
                        break;

                    case GrantTalentItemUseEffectDefinition talent:
                        Ensure(!string.IsNullOrWhiteSpace(talent.TalentId), $"Item '{item.Id}' grant_talent effect is missing talentId.");
                        Ensure(talentIds.Contains(talent.TalentId), $"Item '{item.Id}' references missing talent '{talent.TalentId}'.");
                        break;

                    case SetGenderItemUseEffectDefinition setGender:
                        Ensure(Enum.IsDefined(setGender.Gender),
                            $"Item '{item.Id}' set_gender effect has invalid gender '{setGender.Gender}'.");
                        break;

                    case ReduceMaxResourceRatioItemUseEffectDefinition reduction:
                        Ensure(reduction.StatId is StatType.MaxHp or StatType.MaxMp,
                            $"Item '{item.Id}' reduce_max_resource_ratio effect has unsupported stat '{reduction.StatId}'.");
                        Ensure(double.IsFinite(reduction.Ratio) && reduction.Ratio > 0d && reduction.Ratio < 1d,
                            $"Item '{item.Id}' reduce_max_resource_ratio effect has invalid ratio '{reduction.Ratio}'.");
                        break;

                    case AddStatsItemUseEffectDefinition addStats:
                        Ensure(addStats.Values is { Count: > 0 },
                            $"Item '{item.Id}' add_stats effect has no values.");
                        Ensure(addStats.Values!.All(static entry => Enum.IsDefined(entry.Key)),
                            $"Item '{item.Id}' add_stats effect contains an invalid stat.");
                        Ensure(addStats.Values.All(static entry => entry.Value != 0),
                            $"Item '{item.Id}' add_stats effect contains a zero change.");
                        break;

                    case ForgetSkillItemUseEffectDefinition:
                        Ensure(item is NormalItemDefinition { Type: ItemType.Utility, UseEffects.Count: 1 },
                            $"Item '{item.Id}' forget_skill must be the only effect of a utility item.");
                        break;

                    case RunStoryItemUseEffectDefinition runStory:
                        Ensure(!string.IsNullOrWhiteSpace(runStory.StoryId),
                            $"Item '{item.Id}' run_story effect is missing storyId.");
                        Ensure(repository.StorySegments.ContainsKey(runStory.StoryId),
                            $"Item '{item.Id}' references missing story segment '{runStory.StoryId}'.");
                        Ensure(item is NormalItemDefinition &&
                               item.Type is ItemType.SkillBook or ItemType.SpecialSkillBook or
                                   ItemType.TalentBook or ItemType.Booster or ItemType.Utility or ItemType.QuestItem,
                            $"Item '{item.Id}' run_story effect is only supported by out-of-battle normal items.");
                        Ensure(item.UseEffects is { Count: 1 },
                            $"Item '{item.Id}' run_story effect must be the item's only use effect.");
                        break;
                }
            }

            if (item.Type == ItemType.QuestItem)
                Ensure(item.UseEffects is [] or [RunStoryItemUseEffectDefinition],
                    $"Quest item '{item.Id}' supports only a single run_story use effect.");

            if (item is not EquipmentDefinition &&
                item.Type is not (ItemType.Consumable or ItemType.QuestItem) &&
                item.UseEffects is { Count: > 0 })
            {
                Ensure(item.UseEffects.All(IsSupportedOutOfBattleItemEffect),
                    $"Item '{item.Id}' contains an item effect that is not supported outside battle.");
            }
        }
    }

    private static void ValidateScopedBattleEffects(InMemoryContentRepository repository)
    {
        foreach (var definition in repository.ScopedBattleEffects.Values)
        {
            Ensure(!string.IsNullOrWhiteSpace(definition.Id), "Scoped battle effect has empty id.");
            Ensure(definition.Scope is not null, $"Scoped battle effect '{definition.Id}' has no scope.");
            Ensure(definition.RequiredMembers >= 1,
                $"Scoped battle effect '{definition.Id}' has invalid requiredMembers '{definition.RequiredMembers}'.");
            if (definition.GrantMode == ScopedBattleEffectGrantMode.PerProvider)
            {
                Ensure(definition.RequiredMembers == 1,
                    $"Scoped battle effect '{definition.Id}' with per_provider grant mode must require exactly one member.");
                Ensure(definition.Scope is not ExplicitUnitsBattleUnitSelectorDefinition,
                    $"Scoped battle effect '{definition.Id}' cannot use explicit_units with per_provider grant mode.");
                Ensure(definition.Lifetime != BattleEffectLifetime.RemoveWhenMemberDefeated,
                    $"Scoped battle effect '{definition.Id}' cannot use remove_when_member_defeated with per_provider grant mode.");
            }
            else
            {
                Ensure(definition.Activation != BattleEffectActivation.SourceAlive,
                    $"Scoped battle effect '{definition.Id}' cannot use source_alive with per_team_group grant mode.");
            }
            ValidateScopedSelector(definition.Scope!, definition.Id);
            foreach (var affix in definition.Affixes)
            {
                Ensure(affix is StatModifierAffix or SkillBonusModifierAffix or WeaponBonusModifierAffix or
                    SkillTargetingModifierAffix or TraitAffix or HookAffix,
                    $"Scoped battle effect '{definition.Id}' contains unsupported affix '{affix.GetType().Name}'.");
                if (affix is StatModifierAffix stat)
                    Ensure(stat.Stat is not StatType.MaxHp and not StatType.MaxMp,
                        $"Scoped battle effect '{definition.Id}' cannot modify '{stat.Stat}'.");
                if (affix is HookAffix hook)
                {
                    Ensure(hook.Effects.All(static effect => effect is not GrantScopedBattleEffectDefinition),
                        $"Scoped battle effect '{definition.Id}' cannot recursively grant scoped effects.");
                    ValidateBattleHookAffix(hook, $"Scoped battle effect '{definition.Id}'", repository);
                }
            }
        }
    }

    private static void ValidateScopedSelector(BattleUnitSelectorDefinition selector, string effectId)
    {
        switch (selector)
        {
            case AllUnitsBattleUnitSelectorDefinition:
            case AllAlliesBattleUnitSelectorDefinition:
            case AllEnemiesBattleUnitSelectorDefinition:
            case ExplicitUnitsBattleUnitSelectorDefinition:
                break;
            case NearbyAlliesBattleUnitSelectorDefinition nearby:
                Ensure(nearby.Radius >= 0, $"Scoped battle effect '{effectId}' has invalid radius '{nearby.Radius}'.");
                break;
            case NearbyEnemiesBattleUnitSelectorDefinition nearby:
                Ensure(nearby.Radius >= 0, $"Scoped battle effect '{effectId}' has invalid radius '{nearby.Radius}'.");
                break;
            default:
                throw new InvalidOperationException(
                    $"Scoped battle effect '{effectId}' uses unstable selector '{selector.GetType().Name}'.");
        }
    }

    private static bool IsSupportedOutOfBattleItemEffect(ItemUseEffectDefinition effect) =>
        effect is ForgetSkillItemUseEffectDefinition or
            GrantExternalSkillItemUseEffectDefinition or
            GrantInternalSkillItemUseEffectDefinition or
            GrantSpecialSkillItemUseEffectDefinition or
            GrantTalentItemUseEffectDefinition or
            AddStatsItemUseEffectDefinition or
            SetGenderItemUseEffectDefinition or
            ReduceMaxResourceRatioItemUseEffectDefinition or
            RunStoryItemUseEffectDefinition;

    private static void ValidateShops(InMemoryContentRepository repository)
    {
        foreach (var shop in repository.Shops.Values)
        {
            var productIds = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < shop.Products.Count; index += 1)
            {
                var product = shop.Products[index];
                Ensure(!string.IsNullOrWhiteSpace(product.Id),
                    $"Shop '{shop.Id}' product {index} has empty id.");
                Ensure(productIds.Add(product.Id),
                    $"Shop '{shop.Id}' has duplicate product id '{product.Id}'.");
                var reward = product.Reward ?? throw new InvalidOperationException(
                    $"Shop '{shop.Id}' product {index} is missing reward.");
                ValidateReward(repository, reward, $"Shop '{shop.Id}' product {index}");
                Ensure(product.MaxClaims is null or > 0, $"Shop '{shop.Id}' product {index} has invalid maxClaims.");
                Ensure(product.RefreshDays is null || (product.RefreshDays > 0 && product.MaxClaims is not null),
                    $"Shop '{shop.Id}' product '{product.Id}' refreshDays must be positive and requires maxClaims.");
                Ensure(product.RequiredStoryId is null || repository.StorySegments.ContainsKey(product.RequiredStoryId),
                    $"Shop '{shop.Id}' product '{product.Id}' references missing requiredStoryId '{product.RequiredStoryId}'.");
                Ensure(product.Price is null or >= 0, $"Shop '{shop.Id}' product {index} has invalid price.");
                Ensure(product.PremiumPrice is null or >= 0, $"Shop '{shop.Id}' product {index} has invalid premiumPrice.");
                if (reward is YuanbaoRewardDefinition)
                {
                    Ensure(product.Price is not null && product.PremiumPrice is null,
                        $"Shop '{shop.Id}' product {index} yuanbao reward must be purchased with silver.");
                }
                else if (reward is not ItemRewardDefinition)
                {
                    Ensure(product.Price is not null || product.PremiumPrice is not null,
                        $"Shop '{shop.Id}' product {index} special reward requires an explicit price.");
                }
            }
        }
    }

    private static void ValidateTowers(InMemoryContentRepository repository)
    {
        foreach (var tower in repository.Towers.Values)
        {
            Ensure(!string.IsNullOrWhiteSpace(tower.Id), "Tower definition has empty id.");

            foreach (var stage in tower.Stages)
            {
                Ensure(!string.IsNullOrWhiteSpace(stage.Id), $"Tower '{tower.Id}' has a stage with empty id.");
                Ensure(!string.IsNullOrWhiteSpace(stage.BattleId), $"Tower '{tower.Id}' stage '{stage.Id}' has empty battleId.");
                Ensure(repository.Battles.ContainsKey(stage.BattleId),
                    $"Tower '{tower.Id}' stage '{stage.Id}' references missing battle '{stage.BattleId}'.");

                var rewardIds = new HashSet<string>(StringComparer.Ordinal);
                for (var index = 0; index < stage.Rewards.Count; index += 1)
                {
                    var reward = stage.Rewards[index];
                    Ensure(!string.IsNullOrWhiteSpace(reward.Id),
                        $"Tower '{tower.Id}' stage '{stage.Id}' reward {index} has empty id.");
                    Ensure(rewardIds.Add(reward.Id),
                        $"Tower '{tower.Id}' stage '{stage.Id}' has duplicate reward id '{reward.Id}'.");
                    var definition = reward.Reward ?? throw new InvalidOperationException(
                        $"Tower '{tower.Id}' stage '{stage.Id}' has an empty reward.");
                    ValidateReward(repository, definition,
                        $"Tower '{tower.Id}' stage '{stage.Id}' reward");
                    Ensure(double.IsFinite(reward.Weight) && reward.Weight > 0d,
                        $"Tower '{tower.Id}' stage '{stage.Id}' reward has invalid weight '{reward.Weight}'.");
                    Ensure(reward.MaxClaims is null or > 0,
                        $"Tower '{tower.Id}' stage '{stage.Id}' reward has invalid maxClaims '{reward.MaxClaims}'.");
                }

                foreach (var achievementId in stage.AchievementIds)
                {
                    Ensure(!string.IsNullOrWhiteSpace(achievementId),
                        $"Tower '{tower.Id}' stage '{stage.Id}' has empty achievement id.");

                    var resourceId = AchievementResourcePrefix + achievementId;
                    if (!repository.Resources.TryGetValue(resourceId, out var resource))
                    {
                        throw new InvalidOperationException(
                            $"Tower '{tower.Id}' stage '{stage.Id}' references missing achievement resource '{resourceId}'.");
                    }

                    Ensure(string.Equals(resource.Group, AchievementResourceGroup, StringComparison.Ordinal),
                        $"Tower '{tower.Id}' stage '{stage.Id}' achievement '{achievementId}' must resolve to a '{AchievementResourceGroup}' resource.");
                }
            }
        }
    }

    private static void ValidateReward(
        InMemoryContentRepository repository,
        RewardDefinition reward,
        string context)
    {
        Ensure(reward.Quantity > 0, $"{context} has invalid reward quantity '{reward.Quantity}'.");

        switch (reward)
        {
            case ItemRewardDefinition item:
                Ensure(!string.IsNullOrWhiteSpace(item.ItemId), $"{context} has an empty itemId.");
                Ensure(repository.Items.ContainsKey(item.ItemId),
                    $"{context} references missing item '{item.ItemId}'.");
                return;
            case YuanbaoRewardDefinition:
                return;
            case SkillMaxLevelRewardDefinition fragment:
                Ensure(!string.IsNullOrWhiteSpace(fragment.SkillId), $"{context} has an empty skillId.");
                Ensure(
                    fragment.SkillKind switch
                    {
                        SkillFragmentKind.External => repository.ExternalSkills.ContainsKey(fragment.SkillId),
                        SkillFragmentKind.Internal => repository.InternalSkills.ContainsKey(fragment.SkillId),
                        _ => false,
                    },
                    $"{context} references missing {fragment.SkillKind} skill '{fragment.SkillId}'.");
                return;
            default:
                throw new InvalidOperationException($"{context} uses unsupported reward type '{reward.GetType().Name}'.");
        }
    }

    private static void ValidateLegendSkills(InMemoryContentRepository repository)
    {
        var skillIds = repository.ExternalSkills.Keys
            .Concat(repository.ExternalSkills.Values.SelectMany(skill => skill.FormSkills.Select(form => form.Id)))
            .Concat(repository.InternalSkills.Keys)
            .Concat(repository.InternalSkills.Values.SelectMany(skill => skill.FormSkills.Select(form => form.Id)))
            .ToHashSet(StringComparer.Ordinal);
        var externalSkillIds = repository.ExternalSkills.Keys.ToHashSet(StringComparer.Ordinal);
        var internalSkillIds = repository.InternalSkills.Keys.ToHashSet(StringComparer.Ordinal);
        var specialSkillIds = repository.SpecialSkills.Keys.ToHashSet(StringComparer.Ordinal);
        var talentIds = repository.Talents.Keys.ToHashSet(StringComparer.Ordinal);

        foreach (var legend in repository.LegendSkills)
        {
            Ensure(skillIds.Contains(legend.StartSkill), $"LegendSkill '{legend.Id}' references missing start skill '{legend.StartSkill}'.");
            Ensure(legend.Probability >= 0d && legend.Probability <= 1d, $"LegendSkill '{legend.Id}' has invalid probability '{legend.Probability}'.");
            Ensure(legend.RequiredLevel >= 1, $"LegendSkill '{legend.Id}' has invalid minimum level '{legend.RequiredLevel}'.");

            foreach (var condition in legend.Conditions)
            {
                switch (condition)
                {
                    case RequiredExternalSkillLevelLegendConditionDefinition externalSkill:
                        Ensure(externalSkillIds.Contains(externalSkill.TargetId), $"LegendSkill '{legend.Id}' references missing external skill '{externalSkill.TargetId}'.");
                        Ensure(externalSkill.Level >= 0, $"LegendSkill '{legend.Id}' has invalid external skill requirement level '{externalSkill.Level}'.");
                        break;
                    case RequiredInternalSkillLevelLegendConditionDefinition internalSkill:
                        Ensure(internalSkillIds.Contains(internalSkill.TargetId), $"LegendSkill '{legend.Id}' references missing internal skill '{internalSkill.TargetId}'.");
                        Ensure(internalSkill.Level >= 0, $"LegendSkill '{legend.Id}' has invalid internal skill requirement level '{internalSkill.Level}'.");
                        break;
                    case RequiredSpecialSkillLegendConditionDefinition specialSkill:
                        Ensure(specialSkillIds.Contains(specialSkill.TargetId), $"LegendSkill '{legend.Id}' references missing special skill '{specialSkill.TargetId}'.");
                        break;
                    case RequiredTalentLegendConditionDefinition talent:
                        Ensure(talentIds.Contains(talent.TargetId), $"LegendSkill '{legend.Id}' references missing talent '{talent.TargetId}'.");
                        break;
                }
            }
        }
    }

    // Validate only the retained segments, using the application's command contract.
    public Action<StorySegmentEntry, CommandStep, IReadOnlyList<BranchCase>>? StoryCommandValidator { get; init; }

    private void ValidateStoryContent(InMemoryContentRepository repository)
    {
        ValidateStoryScripts(repository);
        ValidateMapStoryReferences(repository);
    }

    private void ValidateStoryScripts(InMemoryContentRepository repository)
    {
        foreach (var entry in repository.StorySegments.Values)
        {
            ValidateStorySteps(entry.Segment.Steps, repository, $"Story segment '{entry.Id}'", entry, []);
        }
    }

    private void ValidateStorySteps(
        IReadOnlyList<StoryStep> steps,
        InMemoryContentRepository repository,
        string ownerName,
        StorySegmentEntry entry,
        IReadOnlyList<BranchCase> guards)
    {
        foreach (var step in steps)
        {
            switch (step)
            {
                case DialogueStep dialogue:
                    ReadingTextLoader.ValidateDialogue(repository, entry, dialogue.Text);
                    if (entry.DialogueKey(repository.ReadingTexts, dialogue.Text) is { } lineKey)
                        repository.DialogueKeys.Add(lineKey);
                    break;
                case DeleteVariableStep:
                    break;
                case SetVariableStep assignment:
                    ValidateConstantReads(assignment.Value.Root, entry, repository);
                    break;
                case CommandStep command:
                    StoryCommandValidator?.Invoke(entry, command, guards);
                    ValidateConstantReads(command.Call.Root, entry, repository);
                    ValidateStoryMediaCommand(command.Call, repository, ownerName);
                    ValidateBattleCommandReference(repository, command.Call, ownerName);
                    ValidateMapCommandReference(repository, command.Call, ownerName);
                    break;
                case JumpStep jump:
                    Ensure(repository.StorySegments.ContainsKey(jump.Target),
                        $"{ownerName} jumps to missing story segment '{jump.Target}'.");
                    break;
                case CallStep call:
                    Ensure(repository.StorySegments.ContainsKey(call.Target),
                        $"{ownerName} calls missing story segment '{call.Target}'.");
                    break;
                case ReturnStep:
                    break;
                case ChoiceStep choice:
                    Ensure(choice.Blocks.Count > 0, $"{ownerName} has choice without blocks.");
                    foreach (var block in choice.Blocks)
                    {
                        switch (block)
                        {
                            case ChoiceOptionsBlock optionsBlock:
                                ValidateChoiceOptions(optionsBlock.Options, repository, ownerName, entry, guards);
                                break;
                            case ChoiceBranchBlock branchBlock:
                                Ensure(branchBlock.Cases.Count > 0, $"{ownerName} has choice branch without cases.");
                                foreach (var branchCase in branchBlock.Cases)
                                {
                                    ValidateConstantReads(branchCase.When.Root, entry, repository);
                                    ValidateChoiceOptions(branchCase.Options, repository, ownerName, entry, guards);
                                }

                                if (branchBlock.Fallback is not null)
                                {
                                    ValidateChoiceOptions(branchBlock.Fallback, repository, ownerName, entry, guards);
                                }

                                break;
                            default:
                                throw new InvalidOperationException($"Unsupported choice block type '{block.GetType().Name}'.");
                        }
                    }

                    break;
                case BattleStep battle:
                    if (battle.IsEntry)
                    {
                        Ensure(repository.BattleModeReaders?.Contains(entry.ScriptId.Split('/')[0]) == true &&
                            entry.UsesStoryFlow, $"{ownerName} 的 battle_entry 需要本包必选 battle.modes 和 story.flow。");
                        Ensure(repository.BattleEntries.ContainsKey(battle.BattleId),
                            $"{ownerName} references missing battle entry '{battle.BattleId}'.");
                        var binding = repository.BattleEntries[battle.BattleId];
                        if (binding.Rewards != null)
                            Ensure(repository.RewardReaders?.Contains(entry.ScriptId.Split('/')[0]) == true,
                                $"{ownerName} 的战斗奖励需要本包必选 battle.modes 1.11。");
                        if (binding.Statistics != null)
                            Ensure(repository.StatisticsReaders?.Contains(entry.ScriptId.Split('/')[0]) == true,
                                $"{ownerName} 的战斗统计需要本包必选 battle.modes 1.10。");
                        var series = binding.Series;
                        if (series != null)
                        {
                            if (series.Carry != null)
                                Ensure(repository.CarryReaders?.Contains(entry.ScriptId.Split('/')[0]) == true,
                                    $"{ownerName} 的跨场声明需要本包必选 battle.modes 1.9。");
                            Ensure(repository.SeriesReaders?.Contains(entry.ScriptId.Split('/')[0]) == true,
                                $"{ownerName} 的连战需要本包必选 battle.modes 1.8。");
                            Ensure(battle.Outcomes.ContainsKey(Game.Core.Story.BattleOutcome.Win) &&
                                battle.Outcomes.ContainsKey(Game.Core.Story.BattleOutcome.Lose) &&
                                battle.Outcomes.ContainsKey(Game.Core.Story.BattleOutcome.Cancel),
                                $"{ownerName} 的连战需要 win、lose、cancel 分支。");
                            if (battle.CountOverride is { } count)
                            {
                                ValidateConstantReads(count.Root, entry, repository);
                                if (count.Root is LiteralExpressionSyntax n)
                                    Ensure(n.Value.Kind == ExpressionValueKind.Number && n.Value.Number % 1 == 0 &&
                                        n.Value.Number is >= 1 and <= BattleSeries.Limit && series.AcceptsCount((int)n.Value.Number),
                                        $"{ownerName} 的 count 超出连战表范围。");
                            }
                            if (battle.FirstEntry is { } first)
                            {
                                ValidateConstantReads(first.Root, entry, repository);
                                if (first.Root is LiteralExpressionSyntax key)
                                    Ensure(key.Value.Kind == ExpressionValueKind.Text &&
                                        (key.Value.Text == "" || series.Stages[0].Entries.Any(x => x.Id == key.Value.Text)),
                                        $"{ownerName} 的 select 不是首关候选。");
                            }
                        }
                        else Ensure(battle.CountOverride == null && battle.FirstEntry == null && battle.ResultVariable == null,
                            $"{ownerName} 的 count、select 和 result 仅适用于连战入口。");

                        var fields = series == null ? new[] { binding } :
                            series.Stages.SelectMany(x => x.Entries).DistinctBy(x => x.Id).ToArray();
                        foreach (var field in fields)
                        {
                            var parameters = field.Parameters;
                            if (parameters.Adaptation != null || parameters.Exchange != null ||
                                parameters.Strategy?.Any(s => s.CenterValue != null || s.Quotes != null || s.Search != null) == true)
                                Ensure(repository.CenterValueReaders?.Contains(entry.ScriptId.Split('/')[0]) == true,
                                    $"{ownerName} 的战中移交、换形、重登或独立估值需要本包必选 battle.modes 1.12。");
                            if (parameters.Strategy != null)
                                Ensure(repository.StrategyReaders?.Contains(entry.ScriptId.Split('/')[0]) == true,
                                    $"{ownerName} 的AI 策略需要本包必选 battle.modes 1.7。");
                            if (parameters.Candidates != null)
                                Ensure(repository.CandidateReaders?.Contains(entry.ScriptId.Split('/')[0]) == true,
                                    $"{ownerName} 的AI 候选需要本包必选 battle.modes 1.6。");
                            if (parameters.Control != null)
                                Ensure(repository.ControlReaders?.Contains(entry.ScriptId.Split('/')[0]) == true,
                                    $"{ownerName} 的控制权策略需要本包必选 battle.modes 1.5。");
                            if (parameters.Objectives != null)
                                Ensure(repository.ObjectiveReaders?.Contains(entry.ScriptId.Split('/')[0]) == true,
                                    $"{ownerName} 的特殊胜负需要本包必选 battle.modes 1.4。");

                            if (parameters.Field != null)
                                Ensure(repository.FieldReaders?.Contains(entry.ScriptId.Split('/')[0]) == true,
                                    $"{ownerName} 的战场临时规则需要本包必选 battle.modes 1.3。");
                            if (parameters.Encounter != null)
                                Ensure(repository.EncounterReaders?.Contains(entry.ScriptId.Split('/')[0]) == true,
                                    $"{ownerName} 的随机阵容需要本包必选 battle.modes 1.2。");
                            bool deploy = parameters.Deployment != null;
                            if (deploy)
                                Ensure(repository.DeploymentReaders?.Contains(entry.ScriptId.Split('/')[0]) == true,
                                    $"{ownerName} 的选人布阵需要本包必选 battle.modes 1.1。");
                            Ensure(deploy == battle.Outcomes.ContainsKey(Game.Core.Story.BattleOutcome.Cancel),
                                deploy ? $"{ownerName} 的选人入口必须提供 - cancel 分支。"
                                       : $"{ownerName} 未声明 deployment，不能使用 - cancel 分支。");
                        }
                        if (series == null && binding.Parameters.Objectives == null)
                            Ensure(!battle.Outcomes.ContainsKey(Game.Core.Story.BattleOutcome.Draw) &&
                                !battle.Outcomes.ContainsKey(Game.Core.Story.BattleOutcome.Surrender),
                                $"{ownerName} 的 draw / surrender 分支需要 objectives。");
                    }
                    else
                        Ensure(repository.Battles.ContainsKey(battle.BattleId),
                            $"{ownerName} references missing battle '{battle.BattleId}'.");
                    foreach (var (outcome, outcomeSteps) in battle.Outcomes)
                    {
                        ValidateStorySteps(outcomeSteps, repository, $"{ownerName} battle '{battle.BattleId}' outcome '{outcome}'", entry, guards);
                    }

                    break;
                case BranchStep branch:
                    Ensure(branch.Cases.Count > 0, $"{ownerName} has branch without cases.");
                    foreach (var branchCase in branch.Cases)
                    {
                        ValidateConstantReads(branchCase.When.Root, entry, repository);
                        ValidateStorySteps(branchCase.Steps, repository, ownerName, entry,
                            StoryCommandValidator is null ? guards : [.. guards, branchCase]);
                    }

                    if (branch.Fallback is not null)
                    {
                        ValidateStorySteps(branch.Fallback, repository, $"{ownerName} branch fallback", entry, guards);
                    }

                    break;
                default:
                    throw new InvalidOperationException($"Unsupported story step type '{step.GetType().Name}'.");
            }
        }
    }

    private static void ValidateStoryMediaCommand(
        ParsedCall call,
        InMemoryContentRepository repository,
        string ownerName)
    {
        var arguments = call.Root.Arguments;
        var (assetKind, start, end) = call.Root.Name switch
        {
            "background" => (MediaAssetKind.Texture, 0, 1),
            "music" => (MediaAssetKind.Audio, 0, arguments.Count),
            "sound" or "effect" => (MediaAssetKind.Audio, 0, 1),
            "video" or "movie" => (MediaAssetKind.Video, 0, 1),
            "set_portrait" or "head" => (MediaAssetKind.Texture, 1, 2),
            _ => (MediaAssetKind.Texture, 0, 0),
        };

        for (var argumentIndex = start; argumentIndex < end && argumentIndex < arguments.Count; argumentIndex++)
        {
            if (!TryGetLiteralString(arguments[argumentIndex], out var reference))
            {
                continue;
            }

            ValidateRequiredMediaReference(
                reference,
                assetKind,
                $"{ownerName} command '{call.Root.Name}' argument {argumentIndex}",
                repository);
        }
    }

    private static bool TryGetLiteralString(ExpressionSyntax expression, out string value)
    {
        value = string.Empty;
        if (expression is not LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Text } literal)
        {
            return false;
        }

        value = literal.Value.AsString("media reference");
        return true;
    }

    private void ValidateChoiceOptions(
        IReadOnlyList<ChoiceOption> options,
        InMemoryContentRepository repository,
        string ownerName,
        StorySegmentEntry entry,
        IReadOnlyList<BranchCase> guards)
    {
        Ensure(options.Count > 0, $"{ownerName} has choice block without options.");
        foreach (var option in options)
        {
            StoryOptionLoader.Validate(repository, entry, option.Text);
            if (option.When is not null) ValidateConstantReads(option.When.Root, entry, repository);
            ValidateStorySteps(option.Steps, repository, $"{ownerName} choice option '{option.Text}'", entry, guards);
        }
    }

    private static void ValidateMapStoryReferences(InMemoryContentRepository repository)
    {
        foreach (var trigger in repository.WorldTriggers)
        {
            ValidateActionReference(repository, trigger.Action, $"World trigger '{trigger.Id}'");
        }

        foreach (var map in repository.Maps.Values)
        {
            foreach (var location in map.Locations)
            {
                foreach (var mapEvent in location.Events)
                {
                    ValidateActionReference(repository, mapEvent.Action, $"Map '{map.Id}' location '{location.Id}'");
                }
            }
        }
    }

    private static void ValidateActionReference(
        InMemoryContentRepository repository,
        ParsedCall action,
        string owner)
    {
        ValidateMapCommandReference(repository, action, owner);
        if (IsMapCommand(action.Root.Name))
        {
            return;
        }

        if (action.Root.Name == "battle")
        {
            ValidateBattleCommandReference(repository, action, owner);
            return;
        }
        if (!TryGetLiteralActionId(action, out var targetId))
        {
            return;
        }

        var exists = action.Root.Name switch
        {
            "story" => repository.StorySegments.ContainsKey(targetId),
            "shop" => repository.Shops.ContainsKey(targetId),
            _ => true,
        };
        Ensure(exists, $"{owner} action '{action.Root.Name}' references missing target '{targetId}'.");
    }

    private static void ValidateBattleCommandReference(InMemoryContentRepository repository, ParsedCall action, string owner)
    {
        if (action.Root.Name != "battle") return;
        var args = action.Root.Arguments;
        Ensure(args.Count is >= 1 and <= 3, $"{owner} battle requires a battle id and optional win/lose story ids.");
        if (TryGetLiteralString(args[0], out var id))
            Ensure(repository.Battles.ContainsKey(id), $"{owner} action 'battle' references missing target '{id}'.");
        for (var i = 1; i < args.Count; i++)
        {
            if (TryGetLiteralString(args[i], out var storyId) && storyId.Length != 0)
                Ensure(repository.StorySegments.ContainsKey(storyId), $"{owner} battle references missing story '{storyId}'.");
        }
    }

    private static void ValidateMapCommandReference(
        InMemoryContentRepository repository,
        ParsedCall action,
        string owner)
    {
        if (!IsMapCommand(action.Root.Name) ||
            action.Root.Arguments.Count == 0)
        {
            return;
        }

        Ensure(action.Root.Arguments.Count <= 2,
            $"{owner} action '{action.Root.Name}' accepts at most a map id and location id.");
        if (!TryGetLiteralString(action.Root.Arguments[0], out var mapId))
        {
            return;
        }

        Ensure(repository.Maps.TryGetValue(mapId, out var map),
            $"{owner} action '{action.Root.Name}' references missing map '{mapId}'.");
        if (action.Root.Arguments.Count < 2 ||
            !TryGetLiteralString(action.Root.Arguments[1], out var locationId))
        {
            return;
        }

        Ensure(map!.Kind == MapKind.Large,
            $"{owner} action '{action.Root.Name}' cannot specify location '{locationId}' for small map '{mapId}'.");
        Ensure(!string.IsNullOrWhiteSpace(locationId),
            $"{owner} action '{action.Root.Name}' has an empty location id.");
        Ensure(map.Locations.Any(location => string.Equals(location.Id, locationId, StringComparison.Ordinal)),
            $"{owner} action '{action.Root.Name}' references missing location '{locationId}' in map '{mapId}'.");
    }

    private static bool IsMapCommand(string name) =>
        name is "map" or "set_map" or "tutorial";

    private static bool TryGetLiteralActionId(ParsedCall action, out string targetId)
    {
        targetId = string.Empty;
        if (action.Root.Arguments.Count != 1
            || action.Root.Arguments[0] is not LiteralExpressionSyntax
            {
                Value.Kind: ExpressionValueKind.Text,
            } literal)
        {
            return false;
        }

        targetId = literal.Value.AsString("action target id");
        return true;
    }

}
