using Game.Core.Definitions;

namespace Game.Content.Loading;

internal static partial class BattleModeLoader
{
    private static bool ValidCombatant(string key, InMemoryContentRepository repository) =>
        Valid(key) && (key is "all" or "team:1" or "team:2" or "boss" ||
            key.StartsWith("member:", StringComparison.Ordinal) && Valid(key[7..]) ||
            key.StartsWith("character:", StringComparison.Ordinal) && Valid(key[10..]) &&
                repository.Characters.ContainsKey(key[10..]));

    private static IReadOnlyList<BattleExchange> ParseExchange(ModContentInput owner, string id,
        BattleExchange[] rows, InMemoryContentRepository repository)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (rows.Length is < 1 or > 64) throw Error(owner, $"{id}/exchange：需要 1～64 条。");
        foreach (var row in rows)
            if (row == null || !Valid(row.Id) || !keys.Add(row.Id) ||
                !ValidCombatant(row.Actor, repository) || !ValidCombatant(row.Target, repository) ||
                row.Exclude != null && !ValidCombatant(row.Exclude, repository) ||
                row.Skill != null && repository.ExternalSkills.ContainsKey(row.Skill) == repository.SpecialSkills.ContainsKey(row.Skill) ||
                row.Talent != null && !repository.Talents.ContainsKey(row.Talent) ||
                row.Group != null && !Valid(row.Group) || !double.IsFinite(row.Chance) || row.Chance is < 0 or > 1 ||
                (row.Silver == null) == (row.Slot == null) || row.Silver is < -1000000 or > 1000000 ||
                row.Slot is not (null or "weapon" or "armor" or "accessory") ||
                row.Silver != null && !row.ToBag || row.Until is int end && (row.Silver == null || end < row.Silver || end > 1000000))
                throw Error(owner, $"{id}/exchange/{row?.Id}：编号、来源、互斥组、金额、概率或槽位无效。");
        return Array.AsReadOnly(rows);
    }

    private static IReadOnlyList<BattleStrategy> ParseStrategy(ModContentInput owner, string id,
        BattleStrategy[] rows, InMemoryContentRepository repository)
    {
        ContentLoadException Issue(string reason) => Error(owner, $"{id}/strategy：{reason}");
        if (rows.Length is < 1 or > 64) throw Issue("需要 1～64 条策略。");
        var names = new HashSet<string>(StringComparer.Ordinal);
        var earlier = new HashSet<(string, string?)>();
        foreach (var row in rows)
        {
            if (row == null || !Valid(row.Id) || !names.Add(row.Id) ||
                !ValidCombatant(row.Actor, repository) || row.Phase != null && !Valid(row.Phase) ||
                row.Focus != null && !ValidCombatant(row.Focus, repository) ||
                row.Protect != null && !ValidCombatant(row.Protect, repository))
                throw Issue("编号、人物、阵营或阶段无效，或策略重名。");
            if (earlier.Contains(("all", null)) || earlier.Contains(("all", row.Phase)) ||
                earlier.Contains((row.Actor, null)) || !earlier.Add((row.Actor, row.Phase)))
                throw Issue($"{row.Id} 被前面的策略完全遮挡。");
            if (row.Protect != null && row.Post != null ||
                row.Post is { } post && !BattleDeployment.OnBoard(post) ||
                row.Radius is < 0 or > 13 || row.PreferredDistance is < 0 or > 13 ||
                row.Tie is not ("first" or "shortest" or "rank"))
                throw Issue($"{row.Id} 守点、距离或平分规则无效。");

            void Check(params double[] values)
            {
                if (values.Any(v => !double.IsFinite(v) || v is < 0 or > 1000000))
                    throw Issue($"{row.Id} 权重须为 0～1000000 的有限数。");
            }
            var w = row.Scale;
            Check(w.Damage,w.Heal,w.Utility,w.Kill,w.Area,w.FriendlyFire,w.AllyDeath,w.Risk,
                w.Mp,w.Rage,w.Cooldown,w.Item,w.Focus,w.Intercept,w.Guard,w.Move,w.Distance,w.Borrowed);
            if (w.Focus > 0 && row.Focus == null ||
                (w.Intercept > 0 || w.Guard > 0) && row.Protect == null && row.Post == null ||
                w.Distance > 0 && row.PreferredDistance == null)
                throw Issue($"{row.Id} 缺少优先目标、护卫对象、守点或期望距离。");
            if (row.Rank is { } r)
            {
                Check(r.Harmony,r.Affinity,r.Rage,r.Cooldown,r.Borrowed);
                if (r.Shape is { } s) Check(s.Single,s.Plus,s.Star,s.Line,s.Square,s.Fan,s.Ring,s.X,s.Cleave);
            }
            if (row.Medicine is { } m)
            {
                if (m.MpDivisor < 1) throw Issue($"{row.Id} 内力折算除数必须为正。");
                Check(m.NewBuff,m.Detox,m.Rage);
            }
            if (row.CenterValue is { } cell)
            {
                if (!Valid(cell.Skill) || !(cell.Kind switch
                    {
                        "external" => repository.ExternalSkills.ContainsKey(cell.Skill),
                        "special" => repository.SpecialSkills.ContainsKey(cell.Skill),
                        _ => false
                    }))
                    throw Issue($"{row.Id} 未知中心格估值招式 {cell.Kind}/{cell.Skill}。");
                if (cell.Kind == "special" && row.SpecialBase?.Skill == cell.Skill)
                    throw Issue($"{row.Id} 同一特技不能同时指定两种替代估值。");
                Check(cell.Occupied);
                if (cell.Empty is { } empty) Check(empty);
            }
            if (row.Search is { } search && (!search.Valid ||
                search.AllyLimit != null && (row.CenterValue != null || row.Quotes != null) ||
                search.Negative is { } negative && (negative.Count is < 1 or > 128 ||
                    negative.Distinct(StringComparer.Ordinal).Count() != negative.Count ||
                    negative.Any(id => !Valid(id) || !repository.Buffs.ContainsKey(id))) ||
                search.Negative == null && (search.StatusChance != 1 || search.StatusValue != 0)))
                throw Issue($"{row.Id} 候选取样、状态、概率或预计算预算无效。");
            if (row.Quotes is { } quotes)
            {
                var skills = new HashSet<string>(StringComparer.Ordinal);
                if (quotes.Count is < 1 or > 128) throw Issue($"{row.Id} 需要 1～128 条特技报价。");
                foreach (var q in quotes)
                    if (q == null || !Valid(q.Skill) || !skills.Add(q.Skill) ||
                        !repository.SpecialSkills.ContainsKey(q.Skill) || row.SpecialBase?.Skill == q.Skill ||
                        row.CenterValue is { Kind: "special" } existing && existing.Skill == q.Skill ||
                        q.Basis is not ("silver" or "maxHp" or "targetHp" or "constant" or "blockedStep") ||
                        !double.IsFinite(q.Scale) || Math.Abs(q.Scale) > 1000000 ||
                        q.Offset is < -1000000 or > 1000000 || q.Cap is < 0 or > 1000000 ||
                        q.Side is not ("any" or "ally" or "enemy") || q.Steps is < 1 or > 32 ||
                        q.Basis != "blockedStep" && q.Steps != 1)
                        throw Issue($"{row.Id} 特技报价缺少定义、冲突或超出范围。");
            }
            if (row.SpecialBase is { } b)
            {
                if (!Valid(b.Skill) || !repository.SpecialSkills.ContainsKey(b.Skill))
                    throw Issue($"{row.Id} 未知特技 {b.Skill}。");
                Check(b.SelfHp,b.AllyHp,b.EnemyHp);
            }
        }
        return Array.AsReadOnly(rows);
    }

    private static void ValidateStrategy(ModContentInput owner, string id, BattleModeParameters parameters,
        BattleDefinition battle)
    {
        if (parameters.Candidates == null)
            throw Error(owner, $"{id} AI 策略须声明 candidates。");
        foreach (var row in parameters.Strategy!)
        {
            if (row.Phase != null && parameters.Field?.Phases.ContainsKey(row.Phase) != true)
                throw Error(owner, $"{id}/strategy/{row.Id} 引用未知阶段 {row.Phase}。");
            if ((row.Actor == "boss" || row.Protect == "boss" || row.Focus == "boss") &&
                (parameters.Encounter == null || !battle.RandomParticipants.Any(p => p.Boss)))
                throw Error(owner, $"{id}/strategy/{row.Id} boss 需要 encounter 和首领随机位。");
        }
    }
}
