using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;

namespace Game.Application.Mods;

// An upgrade is a single, declared edge between two versions of one primary game.
// A missing mapping never means "guess by name".
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SavePolicy(int ManualSlots = 20, IReadOnlyList<SaveUpgrade>? Upgrades = null)
{
    public const int DefaultSlots = 20;

    public static void CheckSlot(int slot, int count)
    {
        if (count is not (DefaultSlots or 30) || slot < 1 || slot > count)
            throw new ArgumentOutOfRangeException(nameof(slot), slot, $"存档槽必须在 1 到 {count} 之间。");
    }

    internal void Validate(ModManifest game)
    {
        if (game.Type != ModType.Game || ManualSlots is not (DefaultSlots or 30) ||
            game.Capabilities?.Any(x => x is { Id: ModCapabilities.SavePolicy, Optional: false }) != true)
            throw new InvalidOperationException($"{game.Id}: saves 仅限必选 save.policy 1.0 的主游戏，手动槽为 20 或 30。");
        var origins = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in Upgrades ?? [])
        {
            if (row == null || !origins.Add(row.From) || !Version.TryParse(row.From, out var source) ||
                !Version.TryParse(game.Version, out var target) || source >= target)
                throw new InvalidOperationException($"{game.Id}: saves 需要唯一且低于本版的明确来源版本。");
            row.Validate(game);
        }
    }

    public static bool RequiresUpgrade(ModLoadout loadout, IReadOnlyList<ModVersionReference>? saved)
    {
        var game = loadout.PrimaryMod;
        return game.Manifest.Saves?.Upgrades is { Count: > 0 } &&
            (saved is not [var head, ..] || head.Id != game.ModId || head.Version != game.Manifest.Version);
    }

    // Missing struct members would otherwise deserialize as Add(0) and conceal damaged input.
    public static void CheckPayload(string json)
    {
        using var doc = GameJson.ParseDocument(json);
        Visit(doc.RootElement, "save",false);
        static void Visit(JsonElement node, string path, bool inAffix)
        {
            if (node.ValueKind == JsonValueKind.Array)
            {
                int i = 0;
                foreach (var child in node.EnumerateArray()) Visit(child, $"{path}[{++i}]",inAffix);
            }
            if (node.ValueKind != JsonValueKind.Object) return;
            // Non-structural dictionaries can use distinct case-sensitive business keys.
            var equipment = node.EnumerateObject().Any(x => x.Name.Equals("EquipmentDefinitionId",StringComparison.OrdinalIgnoreCase));
            var fields = new Dictionary<string,JsonElement>(equipment || inAffix ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            foreach (var pair in node.EnumerateObject())
                if (!fields.TryAdd(pair.Name,pair.Value))
                    throw new InvalidDataException($"{path}/{pair.Name} 重复。");
            if (fields.ContainsKey("EquipmentDefinitionId") && fields.TryGetValue("Id",out var id))
                path += "/" + id;
            if (inAffix && fields.TryGetValue("type",out var type) && type.ValueKind == JsonValueKind.String &&
                type.GetString()=="skill_bonus_modifier" &&
                (!fields.TryGetValue("SkillId",out var key) || string.IsNullOrWhiteSpace(key.GetString()) ||
                 !fields.TryGetValue("Value",out var amount) || amount.ValueKind != JsonValueKind.Object ||
                 !amount.EnumerateObject().Any(x => x.Name.Equals("Op",StringComparison.OrdinalIgnoreCase)) ||
                 !amount.EnumerateObject().Any(x => x.Name.Equals("Delta",StringComparison.OrdinalIgnoreCase))))
                throw new InvalidDataException($"{path}: 词条缺技能键、运算或数值。");
            foreach (var pair in fields) Visit(pair.Value,path+"/"+pair.Key,
                inAffix || equipment && pair.Key.Equals("ExtraAffixes",StringComparison.OrdinalIgnoreCase));
        }
    }

    public static SaveCopy Prepare(GameSession session, ModLoadout loadout,
        IReadOnlyList<ModVersionReference>? saved, SaveGame original)
    {
        var game = loadout.PrimaryMod.Manifest;
        if (session.IsRetired || !ReferenceEquals(session.Capabilities, loadout.Capabilities) ||
            original.Adventure.NoRegret || original.Version is < SaveGame.MinSupportedVersion or > SaveGame.CurrentVersion ||
            saved is not [var head, ..] || head.Id != game.Id || head.SaveImpact != SaveImpact.Structural ||
            !loadout.CreateVersionReferences().Skip(1).SequenceEqual(saved.Skip(1)) ||
            game.Saves?.Upgrades?.SingleOrDefault(row => row.From == head.Version) is not { } rule)
            throw new InvalidDataException($"{game.Id}: 无可用的同主游戏存档升级路径。");
        var changes = new List<string> { $"{game.Id} {rule.From} → {game.Version}" };
        // Isolate even nested collections and resolved definitions from both the input and live session.
        var copy = JsonSerializer.Deserialize<SaveGame>(JsonSerializer.Serialize(original,GameJson.Default), GameJson.Default)!;
        var candidate = rule.Transform(copy, game, session, changes);
        if (!session.ContentRepository.TryGetMap(candidate.Location.CurrentMapId, out _))
            throw new InvalidDataException($"地图不存在：{candidate.Location.CurrentMapId}");
        var isolated = new GameSession(new GameState(), session.ContentRepository,
            initialProfile: GameProfileRecord.Create(session.Profile).Restore(), config: session.Config,
            capabilities: loadout.Capabilities);
        isolated.SaveGameService.LoadSave(candidate);
        return new(candidate, changes.AsReadOnly());
    }
}

public sealed record SaveCopy(SaveGame Save, IReadOnlyList<string> Changes);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveUpgrade(string From, IReadOnlyList<SaveRename>? InternalSkills = null,
    IReadOnlyList<SaveRename>? Bonuses = null, IReadOnlyList<SaveRename>? Fields = null,
    IReadOnlyList<string>? Drop = null, IReadOnlyList<string>? Fill = null)
{
    internal void Validate(ModManifest owner)
    {
        InvalidOperationException Bad(string key) => new($"{owner.Id}/saves/{From} 无效或冲突的映射：{key}");
        foreach (var map in new[] { InternalSkills, Bonuses, Fields })
        {
            var sources = new HashSet<string>(StringComparer.Ordinal);
            var targets = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in map ?? [])
                if (row == null || string.IsNullOrWhiteSpace(row.Old) || string.IsNullOrWhiteSpace(row.New) ||
                    !sources.Add(row.Old) || !targets.Add(row.New))
                    throw Bad(row?.Old ?? "?");
            if (sources.Overlaps(targets)) throw Bad("链式或循环");
        }
        bool SlotField(string key) => owner.States?.Any(s => s.Key == key && s.Scope is "save" or "round") == true;
        var touched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in Fields ?? [])
            if (!ModCapabilities.IsKey(row.Old) || !SlotField(row.New) ||
                !touched.Add(row.Old) || !touched.Add(row.New)) throw Bad(row.Old);
        foreach (var key in Drop ?? [])
            if (!ModCapabilities.IsKey(key) || !touched.Add(key)) throw Bad(key);
        foreach (var key in Fill ?? [])
            if (!SlotField(key) || !touched.Add(key)) throw Bad(key);
    }

    internal SaveGame Transform(SaveGame save, ModManifest game, GameSession session, List<string> log)
    {
        var repo = session.ContentRepository;
        var inner = (InternalSkills ?? []).ToDictionary(x => x.Old, x => x.New, StringComparer.Ordinal);
        var bonuses = (Bonuses ?? []).ToDictionary(x => x.Old, x => x.New, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        EquipmentRecord Equipment(EquipmentRecord item, string location)
        {
            location += "/" + item.Id;
            if (string.IsNullOrWhiteSpace(item.Id) || !seen.Add(item.Id))
                throw new InvalidDataException($"非法或重复装备实例：{location}");
            var affixes = item.ExtraAffixes.ToArray();
            for (int i = 0; i < affixes.Length; i++)
            {
                if (affixes[i] is not SkillBonusModifierAffix bonus) continue;
                var path = $"{location}/词位{i+1}";
                string id = bonuses.GetValueOrDefault(bonus.SkillId, bonus.SkillId);
                if (!double.IsFinite(bonus.Value.Delta) || !Enum.IsDefined(bonus.Value.Op) ||
                    !repo.TryGetInternalSkill(id,out _) && !repo.TryGetExternalSkill(id,out _) && !repo.TryGetSpecialSkill(id,out _))
                    throw new InvalidDataException($"{path}: {bonus.SkillId} → {id} 无效");
                if (bonus.SkillId == id) continue;
                log.Add($"{path}: {bonus.SkillId} → {id}");
                affixes[i] = bonus with { SkillId = id };
            }
            return item with { ExtraAffixes = affixes };
        }
        InventoryRecord Items(InventoryRecord inventory, string name) => inventory with
        {
            Entries = inventory.Entries.Select(e => e is EquipmentInstanceInventoryEntryRecord x
                ? x with { Equipment = Equipment(x.Equipment,$"{name}/{e.EntryNumber}") } : e).ToArray()
        };
        CharacterRecord Character(CharacterRecord c)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var skills = c.InternalSkills.Select(x =>
            {
                string old = x.InternalSkillDefinitionId;
                string id = inner.GetValueOrDefault(old,old);
                if (!keys.Add(id) || !repo.TryGetInternalSkill(id,out _))
                    throw new InvalidDataException($"人物/{c.Id}/内功 {old} → {id} 不存在或重名。");
                if (old != id) log.Add($"人物/{c.Id}/内功 {old} → {id}");
                return x with { InternalSkillDefinitionId = id };
            }).ToArray();
            return c with { InternalSkills = skills, EquippedItems = c.EquippedItems.ToDictionary(
                p => p.Key, p => Equipment(p.Value,$"人物/{c.Id}/{p.Key}")) };
        }
        var prefix = game.Id + ":";
        var values = (save.ModValues ?? []).ToDictionary(x => x.Key, StringComparer.Ordinal);
        foreach (var key in Drop ?? [])
            if (values.TryGetValue(prefix+key,out var value))
            {
                if (value.Scope is not ("round" or "save")) throw new InvalidDataException(value.Key);
                values.Remove(value.Key);
                log.Add($"移除 {value.Key}");
            }
        foreach (var rename in Fields ?? [])
        {
            if (!values.Remove(prefix+rename.Old,out var old)) continue;
            var key = prefix+rename.New;
            var target = session.Capabilities.States[key];
            if (old.Scope != target.Scope || old.Type != target.Type ||
                !values.TryAdd(key, old with { Key = key, Version = target.Version }))
                throw new InvalidDataException($"{old.Key} → {key} 类型、作用域或目标冲突。");
            target.Check(old.Value,key);
            log.Add($"{old.Key} → {key}");
        }
        foreach (string name in Fill ?? [])
        {
            string key = prefix+name;
            var field = session.Capabilities.States[key];
            if (values.TryAdd(key,new(key,field.Scope,field.Version,field.Type,field.Initial)))
                log.Add($"补初值 {key}");
        }
        return save with
        {
            Characters = save.Characters.Select(Character).ToArray(),
            Inventory = Items(save.Inventory,"背包"),
            Chest = save.Chest is { } chest ? chest with { Inventory = Items(chest.Inventory,"箱子") } : null,
            ModValues = values.Count==0 ? null : values.Values.ToArray()
        };
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveRename(string Old, string New);
