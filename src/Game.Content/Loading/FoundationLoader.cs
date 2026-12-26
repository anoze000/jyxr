using System.Text.Json;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Definitions.Skills;

namespace Game.Content.Loading;

internal static class FoundationLoader
{
    private static readonly JsonSerializerOptions Options = new(JsonContentLoader.ContentJson)
    {
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true
    };

    private sealed record StatSpec(string Id, string Stat, RuleSource Source, string Table, int Order,
        bool BattleOnly = false, bool ScaleCurrent = false, string Actor = "");

    private sealed record DerivedSpec(string Id, RuleSource Source, string Skill,
        int Level = 1, string Group = "", int Priority = 0, string Actor = "");
    private sealed record AccessSpec(string Id, string Item = "", string Tag = "", RuleSource? User = null,
        bool AllowStorage = true, AreaSpec? Area = null);
    private sealed record PolicySpec(string Order = "shape", bool Sight = false, string Selection = "snapshot",
        bool Repeat = false, bool RequireOccupied = false);
    private sealed record AreaSpec(int Range, SkillImpactType Shape, int Size, PolicySpec? Policy = null,
        bool SelfOnly = false, bool InjuredOnly = false);
    private sealed record MoveSpec(int Steps, string Direction = "push", string Collision = "stop");
    private sealed record SpaceSpec(string Id, string Skill, PolicySpec? Policy = null,
        string Side = "default", MoveSpec? Move = null);
    private sealed record DamageSpec(string Id, string Skill, HitSpec[] Hits);
    private sealed record HitSpec(DamageFormula? Formula = null, string Channel = "standard",
        string Hit = "roll", bool Refresh = false, int? Cap = null, double BlockChance = 0,
        double BlockFactor = 0.5, bool StopOnMiss = false, string[]? Skip = null, DamageFormula? Energy = null,
        HitDefence? Defence = null);
    private sealed record ProductRef(string Shop, string Product);
    private sealed record PoolSpec(string Id, int Limit, ProductRef[] Products);
    private sealed record BudgetSpec(string Id, string Skill, string Group = "", int? BaseCooldown = null,
        int Reduction = 0, int CategoryReduction = 0, int DecayEvery = 1, int? Limit = null,
        string Counter = "", bool CountFree = true, string MpTable = "",
        string? ChargeAt = null, SkillPowerCost? PowerCost = null);
    private sealed record Document(StatSpec[]? Stats = null, DerivedSpec[]? Derived = null, MarkRule[]? Marks = null,
        AccessSpec[]? Items = null, PoolSpec[]? Pools = null, BudgetSpec[]? Budgets = null, SpaceSpec[]? Spaces = null,
        DamageSpec[]? Damage = null, CooldownClock? CooldownClock = null, EarlyCooldown[]? EarlyCooldowns = null,
        ImpactOpening[]? Openings = null);

    public static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repository)
    {
        var stats = new List<(string Actor, StatBinding Rule)>();
        var openings = new Dictionary<string, ImpactOpening>(StringComparer.Ordinal);
        var damage = new Dictionary<string, SkillDamagePlan>(StringComparer.Ordinal);
        var spaces = new Dictionary<string, SkillSpace>(StringComparer.Ordinal);
        var budgets = new Dictionary<string, SkillBudget>(StringComparer.Ordinal);
        var marks = new Dictionary<string, MarkRule>(StringComparer.Ordinal);
        var derived = new List<(string Actor, DerivedRule Rule)>();
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        CooldownClock? clock = null;
        var early = new List<EarlyCooldown>();
        foreach (var input in inputs)
        {
            var path = Path.Combine(input.DataDirectoryPath, "rule-bindings.json");
            if (!File.Exists(path)) continue;
            var source = $"{input.ModId}/data/rule-bindings.json";
            ContentLoadException Error(string why) => new($"{source}：{why}");
            if (!input.EnableFoundation) throw Error("所属包须必选 rules.foundation。");
            Document doc;
            try
            {
                doc = JsonSerializer.Deserialize<Document>(File.ReadAllText(path), Options)
                    ?? throw Error("需要规则对象。");
            }
            catch (JsonException e) { throw new ContentLoadException($"{source}：{e.Message}", e); }

            void Register(string id, string actor)
            {
                if (!Valid(id) || actor == null || actor != "" && !repository.Characters.ContainsKey(actor))
                    throw Error($"规则键或角色无效：{id}/{actor}。");
                if (!owners.TryAdd(id, source)) throw Error($"重复规则 {id}，已有来源 {owners[id]}。");
            }
            void CheckSource(string key, RuleSource s)
            {
                if (!ValidSource(s, repository, input))
                    throw Error($"{key} 未知来源、等级或子招：{s}。");
            }
            SpacePolicy ParsePolicy(string id, PolicySpec? value, bool item)
            {
                if (!input.EnableBattleSpace) throw Error($"{id} 需要本包必选 rules.foundation 1.3。");
                var p = value ?? new();
                if (p.Selection is not ("live" or "snapshot") || p.Repeat && (item || p.Selection != "live"))
                    throw Error($"{id} 选择方式无效，只有实时逐格招式可重复命中。");
                var order = p.Order switch
                {
                    "shape" => CellOrder.Shape, "row" => CellOrder.Row,
                    "near" => CellOrder.Near, "far" => CellOrder.Far,
                    _ => throw Error($"{id} 格序无效。")
                };
                return new(order, p.Sight, p.Selection == "live", p.Repeat, p.RequireOccupied);
            }

            int CountSkills(string id) => (repository.ExternalSkills.ContainsKey(id) ? 1 : 0)
                + (repository.SpecialSkills.ContainsKey(id) ? 1 : 0)
                + repository.ExternalSkills.Values.SelectMany(s => s.FormSkills)
                    .Concat(repository.InternalSkills.Values.SelectMany(s => s.FormSkills)).Count(f => f.Id == id);

            if ((doc.CooldownClock != null || doc.EarlyCooldowns != null) && !input.EnableCooldownRules)
                throw Error("冷却时钟与提前行动补偿需要本包必选 rules.foundation 1.9。");
            if (doc.CooldownClock is { } cadence)
            {
                Register(cadence.Id, "");
                if (cadence.ThroughTick < 0) throw Error($"{cadence.Id} 冷却截止时标不能为负。");
                if (clock != null) throw Error($"{cadence.Id} 与 {clock.Id} ({owners[clock.Id]}) 重复声明冷却时钟。");
                clock = cadence;
            }
            foreach (var bonus in doc.EarlyCooldowns ?? [])
            {
                if (bonus == null || bonus.Credit is < 1 or > 50) throw Error("提前补偿幅度应在 1–50。");
                Register(bonus.Id, bonus.Actor);
                CheckSource(bonus.Id, bonus.Source);
                early.Add(bonus);
            }
            if (doc.Openings != null && !input.EnableImpactRules)
                throw Error("openings 需要本包必选 rules.foundation 1.10。");
            foreach (var opening in doc.Openings ?? [])
            {
                if (opening == null) throw Error("openings 中有空项。");
                Register(opening.Id, "");
                if (!Valid(opening.Skill) || CountSkills(opening.Skill) != 1 ||
                    opening.RemoveBuff == null && opening.Push == null ||
                    opening.RemoveBuff != null && !repository.Buffs.ContainsKey(opening.RemoveBuff))
                    throw Error($"{opening.Id} 需要唯一招式和有效的移除状态或推位。");
                if (opening.Push is { } push)
                {
                    CheckSource(opening.Id, push.Source);
                    if (!double.IsFinite(push.Chance) || push.Chance is < 0 or > 1 || push.Steps is < 1 or > 256)
                        throw Error($"{opening.Id} 推位概率或步数无效。");
                }
                if (!openings.TryAdd(opening.Skill, opening))
                    throw Error($"{opening.Id} 重复绑定伤前处理 {opening.Skill}：{openings[opening.Skill].Id}。");
            }

            foreach (var spec in doc.Damage ?? [])
            {
                if (spec == null) throw Error("damage 中有空项。");
                Register(spec.Id, "");
                if (!input.EnableDamageStages) throw Error($"{spec.Id} 需要本包必选 rules.foundation 1.4。");
                if (!Valid(spec.Skill) || CountSkills(spec.Skill) != 1 || repository.SpecialSkills.ContainsKey(spec.Skill))
                    throw Error($"{spec.Id} 需要唯一的普通外功或招式：{spec.Skill}。");
                if (damage.TryGetValue(spec.Skill, out var existing))
                    throw Error($"{spec.Id} 与 {existing.Id} ({owners[existing.Id]}) 重复绑定伤害 {spec.Skill}。");
                if (spec.Hits is not { Length: >= 1 and <= 16 }) throw Error($"{spec.Id} 需要 1 至 16 段。");
                var stages = new List<DamageStage>();
                foreach (var hit in spec.Hits)
                {
                    var where = $"{spec.Id}/hits/{stages.Count + 1}";
                    if (hit == null || hit.Channel is not ("standard" or "true") ||
                        hit.Hit is not ("roll" or "guaranteed") || hit.Cap < 0 ||
                        !double.IsFinite(hit.BlockChance) || hit.BlockChance is < 0 or > 1 ||
                        !double.IsFinite(hit.BlockFactor) || hit.BlockFactor is < 0 or > 1)
                        throw Error($"{where} 通道、命中、限伤或格挡参数无效。");
                    if (hit.Defence is { } guard)
                    {
                        if (!input.EnableImpactRules) throw Error($"{where} defence 需要本包必选 rules.foundation 1.10。");
                        if (!double.IsFinite(guard.ParryChance) || guard.ParryChance is < 0 or > 1 ||
                            guard.MpRate is < 0 or > 10000 || guard.GaugeLoss < 0 ||
                            guard.AboveMaxHp is < 0 or > 10000 || guard.AtLeastHp is < 1 or > 10000 ||
                            guard.ConsumeTurn != null && !repository.Buffs.ContainsKey(guard.ConsumeTurn))
                            throw Error($"{where} 拆招格挡条件、费用或状态无效。");
                    }
                    if (hit.Energy != null && (!input.EnableSettlement || !hit.Energy.IsValid(true, input.EnableImpactRules)))
                        throw Error($"{where} energy 需要本包必选 rules.foundation 1.5 及无抽样公式。");
                    var direct = hit.Channel == "true";
                    var formula = hit.Formula ?? new DamageFormula("damage", []);
                    if (!formula.IsValid(direct, input.EnableImpactRules)) throw Error($"{where} 伤害公式或输入无效。");
                    var skip = new HashSet<string>(StringComparer.Ordinal);
                    var responses = BattleDamageResponse.All;
                    foreach (var key in hit.Skip ?? [])
                    {
                        if (!skip.Add(key)) throw Error($"{where} 重复跳过 {key}。");
                        responses &= ~(key switch
                        {
                            "reduce" => BattleDamageResponse.Reduce, "reflect" => BattleDamageResponse.Reflect,
                            "transfer" => BattleDamageResponse.Transfer, "share" => BattleDamageResponse.Share,
                            "absorb" => BattleDamageResponse.Absorb, "taken" => BattleDamageResponse.Taken,
                            "dealt" => BattleDamageResponse.Dealt | BattleDamageResponse.Lifesteal,
                            "lifesteal" => BattleDamageResponse.Lifesteal,
                            "buffs" or "move" or "confirm" or "resolved" => BattleDamageResponse.None,
                            _ => throw Error($"{where} 不能跳过 {key}。")
                        });
                    }
                    var policy = new BattleDamageSpec(BattleDamageOrigin.Skill,
                        hit.Hit == "roll" ? BattleHitMode.Roll : BattleHitMode.Guaranteed,
                        direct ? BattleMitigation.True : BattleMitigation.Standard, responses);
                    stages.Add(new(formula, policy, hit.Refresh, hit.Cap, hit.BlockChance, hit.BlockFactor,
                        hit.StopOnMiss, !skip.Contains("buffs"), !skip.Contains("move"),
                        !skip.Contains("confirm"), !skip.Contains("resolved"), hit.Energy, hit.Defence));
                }
                damage.Add(spec.Skill, new(spec.Id, stages.AsReadOnly()));
            }

            foreach (var spec in doc.Spaces ?? [])
            {
                if (spec == null) throw Error("spaces 中有空项。");
                Register(spec.Id, "");
                var policy = ParsePolicy(spec.Id, spec.Policy, false);
                if (!Valid(spec.Skill) || CountSkills(spec.Skill) != 1 || repository.SpecialSkills.ContainsKey(spec.Skill))
                    throw Error($"{spec.Id} 需要唯一的普通外功或招式：{spec.Skill}。");
                var side = spec.Side switch
                {
                    "default" => TargetSide.Default, "enemies" => TargetSide.Enemies,
                    "allies" => TargetSide.Allies, "self" => TargetSide.Self,
                    _ => throw Error($"{spec.Id} 阵营无效。")
                };
                Displacement? move = null;
                if (spec.Move is { } m)
                {
                    if (m.Steps is < 1 or > 256 || m.Direction is not ("push" or "pull") ||
                        m.Collision is not ("stop" or "return") || side == TargetSide.Self)
                        throw Error($"{spec.Id} 位移步数、方向、碰撞或对象无效。");
                    move = new(m.Steps, m.Direction == "pull",
                        m.Collision == "return" ? CollisionRule.Return : CollisionRule.Stop);
                }
                if (spaces.TryGetValue(spec.Skill, out var previous))
                    throw Error($"{spec.Id} 与 {previous.Id} ({owners[previous.Id]}) 重复绑定空间规则 {spec.Skill}。");
                spaces.Add(spec.Skill, new(spec.Id, policy, side, move));
            }

            foreach (var spec in doc.Budgets ?? [])
            {
                if (spec == null) throw Error("budgets 中有空项。");
                Register(spec.Id, "");
                if (!Valid(spec.Skill) || spec.Group == null || spec.Group.Trim() != spec.Group ||
                    spec.Counter == null || spec.Counter.Trim() != spec.Counter || spec.MpTable == null ||
                    spec.Limit is <= 0 || spec.Counter != "" && spec.Limit == null ||
                    spec.BaseCooldown < 0 || spec.Reduction < 0 || spec.CategoryReduction < 0 || spec.DecayEvery < 0)
                    throw Error($"{spec.Id} 费用、次数、组或冷却参数无效。");
                if (CountSkills(spec.Skill) != 1) throw Error($"{spec.Id} 可施放招式 {spec.Skill} 不存在或同名有歧义。");
                if ((spec.ChargeAt != null || spec.PowerCost != null) && !input.EnableSkillPayments)
                    throw Error($"{spec.Id} 的 chargeAt、powerCost 需要本包必选 rules.foundation 1.2。");
                var charge = spec.ChargeAt switch
                {
                    null or "cast" => SkillChargePoint.Cast,
                    "hit" => SkillChargePoint.Hit,
                    "eachHit" => SkillChargePoint.EachHit,
                    "success" => SkillChargePoint.Success,
                    _ => throw Error($"{spec.Id} 的 chargeAt 无效：{spec.ChargeAt}。"),
                };
                if (charge is SkillChargePoint.Hit or SkillChargePoint.EachHit &&
                    repository.SpecialSkills.ContainsKey(spec.Skill))
                    throw Error($"{spec.Id} 逐击或命中计费需要普通伤害流程；特技请使用 cast 或 success。");
                if (spec.PowerCost is { } power && !power.IsValid())
                    throw Error($"{spec.Id} 的 powerCost 需要有限正指数、非负倍率和非负下限。");
                if (budgets.TryGetValue(spec.Skill, out var old))
                    throw Error($"{spec.Id} 与 {old.Id} ({owners[old.Id]}) 重复绑定 {spec.Skill}。");
                if (spec.Counter != "" && budgets.Values.FirstOrDefault(b => b.Counter == spec.Counter) is { } other &&
                    (other.Limit != spec.Limit || other.CountFree != spec.CountFree || other.ChargeAt != charge))
                    throw Error($"{spec.Id} 与 {other.Id} ({owners[other.Id]}) 的共享计次策略冲突。");
                RuleTable? mp = null;
                if (spec.MpTable != "" && (!input.EnableTables ||
                    !repository.Tables.Tables.TryGetValue(spec.MpTable, out mp) || mp.Formula == null))
                    throw Error($"{spec.Id} 需要必选 data.tables 及消耗公式 {spec.MpTable}。");
                budgets.Add(spec.Skill, new(spec.Id, spec.Group, spec.BaseCooldown, spec.Reduction,
                    spec.CategoryReduction, spec.DecayEvery, spec.Limit, spec.Counter, spec.CountFree, mp, charge, spec.PowerCost));
            }
            foreach (var spec in doc.Items ?? [])
            {
                if (spec == null) throw Error("items 中有空项。");
                Register(spec.Id, "");
                if (spec.User != null) CheckSource(spec.Id, spec.User);
                if (spec.User?.Kind is "battle" or "buff" || spec.User == null && spec.AllowStorage && spec.Area == null ||
                    spec.Item == null || spec.Tag == null || Valid(spec.Item) == Valid(spec.Tag) ||
                    spec.Item != spec.Item.Trim() || spec.Tag != spec.Tag.Trim())
                    throw Error($"{spec.Id} 需要唯一物品或标签，及有效的受用或存储限制。");
                var items = repository.Items.Values.Where(i => spec.Item != "" ? i.Id == spec.Item :
                    i.TagIds.Contains(spec.Tag)).ToArray();
                if (items.Length == 0) throw Error($"{spec.Id} 未找到物品或标签。");
                ItemArea? area = null;
                if (spec.Area is { } a)
                {
                    var policy = ParsePolicy(spec.Id, a.Policy, true);
                    if (a.Range is < 0 or > 256 || a.Size is < 0 or > 256 || !Enum.IsDefined(a.Shape) ||
                        a.Shape == SkillImpactType.SingleTarget && a.Size != 0)
                        throw Error($"{spec.Id} 范围物品的距离、形状或尺寸无效。");
                    area = new(a.Range, a.Shape, a.Size, policy, a.SelfOnly, a.InjuredOnly);
                }
                foreach (var item in items)
                {
                    if (item.Access is { } other)
                        throw Error($"{item.Id} 与 {other.Id} ({owners[other.Id]}) 受用规则冲突。");
                    if (area != null && (item is not NormalItemDefinition || item.Type != ItemType.Consumable ||
                        item.UseEffects.Count == 0 || item.UseEffects.Any(e => e is not
                            (AddHpItemUseEffectDefinition or AddMpItemUseEffectDefinition or
                             AddHpPercentItemUseEffectDefinition or AddMpPercentItemUseEffectDefinition or
                             AddRageItemUseEffectDefinition or AddBuffItemUseEffectDefinition or
                             DetoxifyItemUseEffectDefinition { Values.Count: >= 2 }))))
                        throw Error($"{spec.Id} 需要只含战内效果的消耗品：{item.Id}。");
                    item.BindAccess(new(spec.Id, spec.User, spec.AllowStorage, area));
                }
            }
            foreach (var spec in doc.Pools ?? [])
            {
                if (spec == null) throw Error("pools 中有空项。");
                Register(spec.Id, "");
                if (spec.Limit <= 0 || spec.Products is not { Length: > 0 })
                    throw Error($"{spec.Id} 需要正限额和商品。");
                var members = new Dictionary<ShopProductKey, ShopProductDefinition>();
                foreach (var p in spec.Products)
                {
                    if (p == null || !Valid(p.Shop) || !Valid(p.Product) ||
                        !repository.Shops.TryGetValue(p.Shop, out var shop) ||
                        shop.Products.FirstOrDefault(x => x.Id == p.Product) is not { } product ||
                        !members.TryAdd(new(p.Shop, p.Product), product))
                        throw Error($"{spec.Id} 商品不存在或重复：{p}。");
                    if (product.Pool is { } other)
                        throw Error($"{p} 与 {other.Id} ({owners[other.Id]}) 限购冲突。");
                }
                if (members.Values.Select(p => p.RefreshDays).Distinct().Count() != 1)
                    throw Error($"{spec.Id} 共享限购需要相同刷新周期。");
                var pool = new ClaimPool(spec.Id, spec.Limit, members.Keys.ToArray());
                foreach (var p in members.Values) p.BindPool(pool);
            }
            foreach (var mark in doc.Marks ?? [])
            {
                if (mark == null) throw Error("marks 中有空项。");
                Register(mark.Id, "");
                if (!Valid(mark.Group) || mark.BookLimit < 0 || mark.StoryLimit < 0 ||
                    mark.BookLimit == 0 && mark.StoryLimit == 0 ||
                    (mark.BookLimit == 0 ? mark.Book != "" : !Valid(mark.Book) ||
                        !repository.Items.TryGetValue(mark.Book, out var book) || book is EquipmentDefinition))
                    throw Error($"{mark.Id} 来源上限、分组或专用物品无效。");
                if (marks.Values.Any(r => r.Group == mark.Group && r.Exclusive != mark.Exclusive))
                    throw Error($"{mark.Id} 同一标记组的互斥策略不一致。");
                marks.Add(mark.Id, mark);
            }
            foreach (var spec in doc.Derived ?? [])
            {
                if (spec == null) throw Error("derived 中有空项。");
                Register(spec.Id, spec.Actor);
                CheckSource(spec.Id, spec.Source);
                if (spec.Source.Kind is "battle" or "buff" || !Valid(spec.Skill) ||
                    !repository.SpecialSkills.TryGetValue(spec.Skill, out var target) || spec.Level < 1 ||
                    spec.Group == null || spec.Group.Trim() != spec.Group)
                    throw Error($"{spec.Id} 绝招、来源、组或等级无效。");
                derived.Add((spec.Actor, new(spec.Id, spec.Source, target, spec.Level, spec.Group, spec.Priority)));
            }
            foreach (var spec in doc.Stats ?? [])
            {
                if (spec == null) throw Error("stats 中有空项。");
                Register(spec.Id, spec.Actor);
                CheckSource(spec.Id, spec.Source);
                if (!input.EnableTables || spec.Table == null || !repository.Tables.Tables.TryGetValue(spec.Table, out var table)
                    || table.Formula == null) throw Error($"{spec.Id} 需要必选 data.tables 及公式表 {spec.Table}。");
                if (!StatCatalog.TryParse(spec.Stat, out var stat) ||
                    spec.Source.Kind is "battle" or "buff" && !spec.BattleOnly ||
                    spec.ScaleCurrent && (!spec.BattleOnly || spec.Source.Kind == "buff" ||
                        stat is not (StatType.MaxHp or StatType.MaxMp)))
                    throw Error($"{spec.Id} 属性、战斗域或入场比例无效。");
                var previous = stats.FirstOrDefault(x => x.Rule.Stat == stat && x.Rule.Order == spec.Order &&
                    (x.Actor == "" || spec.Actor == "" || spec.Actor == x.Actor)).Rule;
                if (previous != null) throw Error($"{spec.Id} 与 {previous.Id} ({owners[previous.Id]}) 的 {stat} 顺序冲突。");
                stats.Add((spec.Actor, new(spec.Id, stat, spec.Source, table, spec.Order, spec.BattleOnly, spec.ScaleCurrent)));
            }
        }
        if (owners.Count == 0) return;
        repository.FoundationMarks = marks.Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var (id, source) in derived.Select(x => (x.Rule.Id, x.Rule.Source))
            .Concat(stats.Select(x => (x.Rule.Id, x.Rule.Source)))
            .Concat(early.Select(x => (x.Id, x.Source)))
            .Concat(openings.Values.Where(x => x.Push != null).Select(x => (x.Id, x.Push!.Source)))
            .Concat(repository.Items.Values.Select(x => x.Access).OfType<ItemAccessRule>()
                .Where(a => a.User != null).Select(a => (a.Id, a.User!))))
            if (source.Kind == "mark" && !marks.ContainsKey(source.Id))
                throw new ContentLoadException($"{owners[id]}：{id} 未声明标记 {source.Id}。");
        foreach (var actor in repository.Characters.Values)
        {
            bool Matches(string id) => id.Length == 0 || id == actor.Id;
            actor.BindRules(new CharacterRules
            {
                Marks = marks,
                Openings = openings,
                DamagePlans = damage,
                Spaces = spaces,
                CooldownClock = clock,
                EarlyCooldowns = early.Where(x => Matches(x.Actor)).ToArray(),
                Budgets = budgets,
                Derived = derived.Where(x => Matches(x.Actor)).Select(x => x.Rule)
                    .OrderByDescending(r => r.Priority).ThenBy(r => r.Id, StringComparer.Ordinal).ToArray(),
                Stats = stats.Where(x => Matches(x.Actor)).Select(x => x.Rule).OrderBy(x => x.Order).ToLookup(x => x.Stat)
            });
        }
    }

    internal static bool ValidSource(RuleSource s, InMemoryContentRepository repository, ModContentInput? input = null)
    {
        if (s == null || s.Id == null || s.Form == null || s.Level < 1 ||
            s.Form != "" && s.Kind is not ("internal" or "external") ||
            s.Level != 1 && s.Kind is not ("internal" or "external" or "buff"))
            return false;
        return s.Kind switch
        {
            "actor" or "battle" => s.Id == "",
            "mark" => Valid(s.Id),
            "companion" => input?.EnableCompanions == true && Valid(s.Id) &&
                repository.Characters.Values.Any(c => c.Companion?.Id == s.Id),
            "relation" => input?.EnableContext == true && Valid(s.Id),
            "talent" => repository.Talents.ContainsKey(s.Id),
            "equipment" => repository.Equipments.ContainsKey(s.Id),
            "internal" => repository.InternalSkills.TryGetValue(s.Id, out var inner) &&
                (s.Form == "" || inner.FormSkills.Any(x => x.Id == s.Form)),
            "external" => repository.ExternalSkills.TryGetValue(s.Id, out var outer) &&
                (s.Form == "" || outer.FormSkills.Any(x => x.Id == s.Form)),
            "buff" => repository.Buffs.ContainsKey(s.Id),
            _ => false
        };
    }

    private static bool Valid(string key) => !string.IsNullOrWhiteSpace(key) && key.Trim() == key;
}
