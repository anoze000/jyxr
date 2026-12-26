using System.Text.Json.Nodes;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;

namespace Game.Content.Loading;

// A reference lives on the JSON leaf, not its spelling or its array position. Restore
// logical strings BEFORE patch tests; replace/remove drops the leaf, move retains it.
internal sealed class DataTextLoader(IReadOnlyList<LanguagePack> packs, List<ContentOrigin> origins)
{
    private sealed record Reference(string Mod, string File, string Key, string Original);
    private readonly Dictionary<JsonNode, Reference> _leaves = new(ReferenceEqualityComparer.Instance);
    private readonly List<(object Owner, string Field, Reference Ref, LanguageSlot Slot)> _final = [];
    private readonly Dictionary<string, LanguagePack> _sources =
        packs.Where(p => !p.IsTranslation).ToDictionary(p => p.Provider, StringComparer.Ordinal);

    public void Unwrap(JsonNode? root, string mod, string file)
    {
        if (_sources.Count == 0) return;
        Visit(root, "");

        void Visit(JsonNode? node, string field)
        {
            if (node is JsonObject obj)
            {
                if (obj.TryGetPropertyValue("$loc", out var keyNode))
                {
                    if (obj.Count != 2 || keyNode is not JsonValue k || !k.TryGetValue<string>(out var key) ||
                        obj["source"] is not JsonValue s || !s.TryGetValue<string>(out var source) ||
                        !_sources.TryGetValue(mod, out var pack) || pack.Exact(pack.DefaultLanguage, key)?.Value != source)
                        throw new ContentLoadException($"{mod}/{file} {obj.GetPath()} {keyNode}：$loc 需要本包 text.languages 及与 source 一致的默认键。");
                    if (field is "id" or "category" or "type" or "op" or "kind" or "path" or "target" ||
                        node.Parent == null)
                        throw new ContentLoadException($"{mod}/{file} {obj.GetPath()}：不能本地化身份或操作。");
                    var leaf = JsonValue.Create(source)!;
                    node.ReplaceWith(leaf);
                    _leaves.Add(leaf, new(mod, file, key, source));
                    return;
                }
                foreach (var (key, child) in obj.ToArray()) Visit(child, key);
            }
            else if (node is JsonArray list)
                for (int i = 0; i < list.Count; i++) Visit(list[i], field);
        }
    }

    public JsonNode? Copy(JsonNode? node)
    {
        var clone = node?.DeepClone();
        if (_leaves.Count > 0 && node != null) Carry(node, clone!);
        return clone;

        void Carry(JsonNode old, JsonNode next)
        {
            if (_leaves.TryGetValue(old, out var text)) _leaves.Add(next, text);
            else if (old is JsonObject obj)
            {
                foreach (var (property, child) in obj)
                    if (child != null) Carry(child, next[property]!);
            }
            else if (old is JsonArray list)
                for (int i = 0; i < list.Count; i++)
                    if (list[i] != null) Carry(list[i]!, next[i]!);
        }
    }

    // Derived labels stand beside the protected ID and never enter the gameplay schema.
    private readonly Dictionary<JsonObject, JsonNode> _derived = new(ReferenceEqualityComparer.Instance);
    public void TakeLabels(JsonObject package)
    {
        if (_leaves.Count == 0) return;
        foreach (var map in package["maps"]!.AsArray())
            if (map?["locations"] is JsonArray locations)
                foreach (var location in locations)
                    if (location is JsonObject o) Take(o, o["id"]?.ToString());
        foreach (var resource in package["resources"]!.AsArray())
            if (resource is JsonObject o && o["group"]?.ToString() == "nick" &&
                o["id"]?.ToString() is { } id && id.StartsWith("nick.", StringComparison.Ordinal))
                Take(o, id[5..]);

        void Take(JsonObject owner, string? original)
        {
            if (owner["displayName"] is not { } label || !_leaves.TryGetValue(label, out var text)) return;
            if (text.Original != original)
                throw new ContentLoadException($"{text.File} {text.Key}：派生名称与身份不符。");
            // A later explicit name takes precedence over a formerly derived location label.
            if (owner["name"] == null) _derived.Add(owner, label);
            owner.Remove("displayName");
        }
    }

    // Bind after patches: a tier may have moved or been replaced. Only its dialogue is display text.
    public void BindTraining(JsonObject raw, GameConfig config)
    {
        foreach (var (node, reference) in _leaves)
        {
            if (node.Root != raw) continue;
            if (node.Parent is not JsonObject tier || tier["dialogue"] != node ||
                tier.Parent is not JsonArray rows || rows != raw["lightnessTrainingRewards"])
                throw new ContentLoadException($"{reference.File} gameConfig:{node.GetPath()}：此字段不能使用 $loc。");
            var index = rows.IndexOf(tier);
            var slot = new LanguageSlot("data-text:gameConfig", null, $"/lightnessTrainingRewards/{index}/dialogue");
            origins.Add(new(slot.Kind, slot.Id, slot.Path, reference.Mod, reference.File, "localize"));
            _final.Add((config.LightnessTrainingRewards[index], "dialogue", reference, slot));
        }
    }

    public void Materialize(JsonObject raw, ContentPackage package)
    {
        if (_leaves.Count == 0) return;
        foreach (var spec in ContentTypeCatalog.All)
        {
            var rows = raw[spec.PackagePropertyName]!.AsArray();
            // The two lists are produced by one deserialization, before repository indexes
            // or sort orders exist. No index is used to look up a translation after this pass.
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i]!.AsObject();
                string id = row["id"]!.GetValue<string>();
                object? root = spec.Kind switch
                {
                    "battle" => package.Battles[i], "character" => package.Characters[i],
                    "growTemplate" => package.GrowTemplates[i],
                    "item" => package.Items[i], "itemTag" => package.ItemTags[i],
                    "externalSkill" => package.ExternalSkills[i], "internalSkill" => package.InternalSkills[i],
                    "specialSkill" => package.SpecialSkills[i], "legendSkill" => package.LegendSkills[i],
                    "buff" => package.Buffs[i], "talent" => package.Talents[i],
                    "scopedBattleEffect" => package.ScopedBattleEffects[i],
                    "map" => package.Maps[i], "shop" => package.Shops[i], "sect" => package.Sects[i],
                    "tower" => package.Towers[i], "resource" => package.Resources[i], "gameTip" => package.GameTips[i],
                    _ => null
                };
                Walk(row, root, "", "", "");

                void Walk(JsonNode? node, object? owner, string field, string schema, string path)
                {
                    if (node == null) return;
                    if (_leaves.TryGetValue(node, out var reference))
                    {
                        if (owner == null || !Allowed(owner, schema))
                            throw new ContentLoadException($"{reference.File} {spec.Kind}:{id}{path}：此字段不能使用 $loc。");
                        var slot = new LanguageSlot("data-text:" + spec.Kind, id, path);
                        origins.Add(new(slot.Kind, id, path, reference.Mod, reference.File, "localize"));
                        _final.Add((owner, field, reference, slot));
                    }
                    else if (node is JsonObject obj)
                    {
                        if (_derived.TryGetValue(obj, out var label))
                            Walk(label, owner, "displayName", "displayName", path + "/displayName");
                        foreach (var (property, child) in obj)
                        {
                            if (child == null) continue;
                            object? nested = (owner, property) switch
                            {
                                (SkillAffixDefinition a, "effect") => a.Effect,
                                (SpecialSkillDefinition s, "speech") => s.Speech,
                                _ => null
                            };
                            if (nested != null) Walk(child, nested, "", "", path + "/" + property);
                            else Walk(child, owner, Join(field, property), Join(schema, property), path + "/" + property);
                        }
                    }
                    else if (node is JsonArray list)
                    {
                        for (int n = 0; n < list.Count; n++)
                        {
                            var child = list[n];
                            var nested = Child(owner, schema, n);
                            var key = child is JsonObject item && item["id"] is JsonValue ident
                                ? "@" + ident.ToString().Replace("~", "~0").Replace("/", "~1") : n.ToString();
                            Walk(child, nested ?? owner, nested != null ? "" : Join(field, n.ToString()),
                                nested != null ? "" : schema, path + "/" + key);
                        }
                    }
                }
            }
        }
    }

    private static string Join(string prefix, string field) => prefix.Length == 0 ? field : prefix + "/" + field;

    private static object? Child(object? parent, string field, int i) => (parent, field) switch
    {
        (MapDefinition d, "locations") => d.Locations[i],
        (MapLocationDefinition d, "events") => d.Events[i],
        (TowerDefinition d, "stages") => d.Stages[i],
        (BattleDefinition d, "randomParticipants") => d.RandomParticipants[i],
        (ExternalSkillDefinition d, "formSkills") => d.FormSkills[i],
        (InternalSkillDefinition d, "formSkills") => d.FormSkills[i],
        (ExternalSkillDefinition d, "affixes") => d.Affixes[i],
        (InternalSkillDefinition d, "affixes") => d.Affixes[i],
        (IAffixProvider d, "affixes") => d.Affixes[i],
        (HookAffix d, "effects") => d.Effects[i],
        _ => null
    };

    private static bool Allowed(object owner, string field) => owner switch
    {
        CharacterDefinition or GrowTemplateDefinition or ShopDefinition or ItemTagDefinition or BattleDefinition or
            BattleRandomParticipantDefinition or LegendSkillDefinition or TowerStageDefinition => field == "name",
        MapLocationDefinition => field is "name" or "displayName" or "description",
        MapEventDefinition or GrantModelAffix => field == "description",
        GameTipDefinition => field == "text",
        ResourceDefinition d => field == "displayName" && d.Group == "nick" ||
            field == "value" && d.Group is "人物" or "nick" or "ItemTrigger",
        SectDefinition => field is "name" or "description" or "primaryFocus" or "signatureSkillNames"
            or "masterNames" or "traitTags",
        BattleSpeechDefinition => field == "lines",
        CustomBattleEffectDefinition => field is "parameters/speech" or "parameters/skipReason" or
            "parameters/floatText" or "parameters/text" or "parameters/speechLines" or "parameters/speech/lines"
            or "parameters/carefulSpeech/lines" or "parameters/smartSpeech/lines"
            or "parameters/skillSpeechLines" or "parameters/internalSkillSpeechLines",
        ItemDefinition or ExternalSkillDefinition or InternalSkillDefinition or SpecialSkillDefinition or
            FormSkillDefinition or BuffDefinition or TalentDefinition or MapDefinition or TowerDefinition
            => field is "name" or "description",
        _ => false
    };

    public DataTextCatalog Publish(LoadedLanguageCatalog? catalog) => _final.Count == 0
        ? DataTextCatalog.Empty
        : new(_final.Select(x => (x.Owner, x.Field, new RuleTextBinding(catalog!, x.Slot,
            x.Ref.Mod, x.Ref.Key, x.Ref.Original, null, []))));
}
