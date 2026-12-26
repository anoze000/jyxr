using System.Text.Json;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Expressions;

namespace Game.Content.Loading;

internal static class ProgressionLoader
{
    private static readonly JsonSerializerOptions Options = new(JsonContentLoader.ContentJson)
    {
        AllowDuplicateProperties = false, RespectRequiredConstructorParameters = true
    };

    internal static T[] Read<T>(ModContentInput input, string file, bool enabled, string capability)
    {
        var path = Path.Combine(input.DataDirectoryPath, file);
        if (!File.Exists(path)) return [];
        if (!enabled) throw new ContentLoadException($"{input.ModId}/{file} 需要必选 {capability}。");
        try
        {
            var rows = JsonSerializer.Deserialize<T[]>(File.ReadAllText(path), Options);
            if (rows == null || rows.Any(r => r == null)) throw new JsonException("需要非空条目数组。");
            return rows;
        }
        catch (JsonException ex) { throw new ContentLoadException($"{input.ModId}/{file}：{ex.Message}", ex); }
    }

    internal static bool Key(string? value) => !string.IsNullOrWhiteSpace(value) && value.Trim() == value;
    internal static bool Stats(Dictionary<StatType, int>? stats) => stats == null ||
        stats.All(p => Enum.IsDefined(p.Key) && p.Key != StatType.Wuxue && p.Value > 0);

    internal static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repo)
    {
        repo.GrowthReaders = inputs.Where(i => i.EnableGrowth).Select(i => i.ModId).ToHashSet(StringComparer.Ordinal);
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var input in inputs)
        foreach (var plan in Read<GrowthPlan>(input, "growth-plans.json", input.EnableGrowth, "rules.growth"))
        {
            ContentLoadException Error(string why) => new($"{input.ModId}/growth-plans.json/{plan.Id}：{why}。");
            if (!Key(plan.Id) || !Key(plan.Actor) || !repo.Characters.TryGetValue(plan.Actor, out var actor))
                throw Error("方案或角色无效");
            if (owners.TryGetValue(plan.Id, out var previous) ||
                actor.Growth != null && owners.TryGetValue(actor.Growth.Id, out previous))
                throw Error($"方案或角色与 {previous} 重复");
            if (plan.Steps is not { Length: > 0 and <= 1000 } || actor.Level < 1 || actor.Level > plan.MaxLevel ||
                plan.Steps.Any(s => s == null || s.Cost <= 0 || s.Points < 0 || !Stats(s.Stats) ||
                    s.Credits?.Any(c => !Key(c.Key) || c.Value <= 0) == true) ||
                plan.Steps.Sum(s => (long)s.Cost) + (plan.Strict ? 1 : 0) > int.MaxValue)
                throw Error("经验曲线、等级或逐级产出无效");
            foreach (var step in plan.Steps)
                if (step.Gate is { } gate && (gate.Round < 1 || gate.Silver < 0 ||
                    (gate.Item == "" ? gate.Quantity != 0 : !Key(gate.Item) || gate.Quantity <= 0 ||
                        !repo.Items.TryGetValue(gate.Item, out var material) || material is EquipmentDefinition)))
                    throw Error("突破周目、费用或材料无效");
            var keys = new HashSet<(int, string)>();
            foreach (var cap in plan.Capacities ?? [])
                if (cap == null || cap.External < 0 || cap.Internal < 0 || cap.Round < 1 ||
                    !keys.Add((cap.Round, cap.Template)) || cap.Template == null ||
                    cap.Template != "" && !repo.GrowTemplates.ContainsKey(cap.Template))
                    throw Error("容量、周目或模板冲突");
            var options = new HashSet<string>(StringComparer.Ordinal);
            var categories = plan.Steps.SelectMany(s => (s.Credits ?? []).Keys).ToHashSet(StringComparer.Ordinal);
            foreach (var choice in plan.Choices ?? [])
                if (choice == null || !Key(choice.Id) || !Key(choice.Group) || !Key(choice.Label) ||
                    !options.Add(choice.Id) || !Stats(choice.Stats) || choice.Points < 0 || choice.Spend < 0 ||
                    choice.MinLevel < 1 || choice.MinLevel > plan.MaxLevel || choice.Round < 1 ||
                    (choice.Spend == 0 ? choice.Credit != "" : !Key(choice.Credit) || !categories.Contains(choice.Credit)) ||
                    choice.Template == null || choice.Template != "" && !repo.GrowTemplates.ContainsKey(choice.Template) ||
                    (choice.Gift == "" ? choice.Quantity != 0 : !Key(choice.Gift) || choice.Quantity < 1 ||
                        !repo.Items.TryGetValue(choice.Gift, out var gift) || gift is EquipmentDefinition))
                    throw Error("选项键、预算、模板或赠品无效");
            owners.Add(plan.Id, input.ModId);
            actor.BindGrowth(plan);
        }
    }
}

public sealed partial class JsonContentLoader
{
    private static void ValidateProgressionCall(CallExpressionSyntax call, CallSite site, InMemoryContentRepository repo)
    {
        if (call.Name is "buy_offer" or "offer_paid")
        {
            if (repo.PaymentsReaders?.Contains(site.ScriptId.Split('/')[0]) != true ||
                (call.Name == "buy_offer"
                    ? call.Arguments.Count is < 3 or > 6 ||
                      call.Arguments.Count > 3 && repo.ConditionSources.GetValueOrDefault(site.ScriptId.Split('/')[0])?.StoryLanguages != true
                    : call.Arguments.Count != 2) ||
                call.Arguments.Skip(3).Any(a => a is LiteralExpressionSyntax { Value.Kind: not ExpressionValueKind.Text }) ||
                call.Arguments.Take(3).Any(a => a is LiteralExpressionSyntax arg &&
                    (arg.Value.Kind != ExpressionValueKind.Text || !ProgressionLoader.Key(arg.Value.Text))) ||
                call.Arguments[0] is LiteralExpressionSyntax shop &&
                call.Arguments[1] is LiteralExpressionSyntax product &&
                repo.Shops.GetValueOrDefault(shop.Value.Text!)?.Products
                    .Any(x => x.Id == product.Value.Text && x.PaymentKey != null) != true)
                throw new ContentLoadException($"{site.ScriptId}/{site.Id}/{call.Name} 需要必选 economy.payments 和有效的联合付款商品。");
            return;
        }
        if (call.Name is "companion_bind" or "companion_enable" or "companion_allow" or
            "companion_has" or "companion_master" or "companion_enabled" or "companion_allowed" or "companion_eligible")
        {
            CompanionsLoader.Check(call, site.ScriptId, repo);
            return;
        }
        if (call.Name is "train_skill" or "mastery_value" or "practice_exp")
        {
            var args = call.Arguments;
            if (repo.MasteryReaders?.Contains(site.ScriptId.Split('/')[0]) != true)
                throw new ContentLoadException($"{site.ScriptId}/{site.Id}/{call.Name} 需要必选 skill.mastery。");
            if (args.Count != (call.Name == "practice_exp" ? 2 : 4) ||
                args.Take(call.Name == "train_skill" ? 3 : 4).Any(a => a is LiteralExpressionSyntax x &&
                    (x.Value.Kind != ExpressionValueKind.Text || !ProgressionLoader.Key(x.Value.Text))) ||
                call.Name != "practice_exp" && args[1] is LiteralExpressionSyntax kind &&
                    (kind.Value.Text is not ("external" or "internal") ||
                    args[2] is LiteralExpressionSyntax keyArg && (kind.Value.Text == "external"
                        ? repo.ExternalSkills.GetValueOrDefault(keyArg.Value.Text!)?.Mastery
                        : repo.InternalSkills.GetValueOrDefault(keyArg.Value.Text!)?.Mastery) == null))
                throw new ContentLoadException($"{site.ScriptId}/{site.Id}/{call.Name} 武学曲线或参数无效。");
            return;
        }
        if (call.Name is "train_growth" or "train_lightness")
        {
            if (repo.TrainingOwners?.Contains(site.ScriptId.Split('/')[0]) != true ||
                call.Arguments.Count != 4 || call.Arguments.Any(i => i is not LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Text }))
                throw new ContentLoadException($"{site.ScriptId}/{site.Id} 需要必选 rules.training 及四个固定文本参数。");
            var args = call.Arguments.Cast<LiteralExpressionSyntax>().Select(i => i.Value.Text!).ToArray();
            try
            {
                if (call.Name == "train_growth") _ = new TrainingGrowth(args[0], args[1], args[2], args[3]);
                else
                {
                    _ = new TrainingGrowth("qinggong", args[0], args[1], args[2]);
                    ExpressionSymbol.Validate(args[3]);
                }
            }
            catch (ArgumentException ex) { throw new ContentLoadException($"{site.ScriptId}/{site.Id} {ex.Message}"); }
            return;
        }
        if (call.Name == "forge_equipment")
        {
            if (repo.ForgeReaders?.Contains(site.ScriptId.Split('/')[0]) != true)
                throw new ContentLoadException($"{site.ScriptId}/{site.Id} 需要必选 equipment.crafting。");
            if (call.Arguments.Count is < 2 or > 3 ||
                call.Arguments.Any(a => a is LiteralExpressionSyntax x && (x.Value.Kind != ExpressionValueKind.Text || !ProgressionLoader.Key(x.Value.Text))) ||
                call.Arguments[0] is LiteralExpressionSyntax key && repo.ForgeKeys?.Contains(key.Value.Text ?? "") != true)
                throw new ContentLoadException($"{site.ScriptId}/{site.Id} 未知配方或装备改造参数错误。");
            return;
        }
        int count = call.Name switch
        {
            "breakthrough" or "growth_value" => 2,
            "growth_choose" => 3,
            _ => 0
        };
        if (count == 0) return;
        var owner = site.ScriptId.Split('/')[0];
        if (repo.GrowthReaders?.Contains(owner) != true)
            throw new ContentLoadException($"{site.ScriptId}/{site.Id}/{call.Name} 需要必选 rules.growth。");
        if (call.Arguments.Count != count || call.Arguments.Any(a => a is LiteralExpressionSyntax l &&
            (l.Value.Kind != ExpressionValueKind.Text || !ProgressionLoader.Key(l.Value.Text))))
            throw new ContentLoadException($"{site.ScriptId}/{site.Id}/{call.Name} 需要 {count} 个非空文本参数。");
    }
}
