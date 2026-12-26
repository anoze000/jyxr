using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed record OpeningPush(RuleSource Source, double Chance, int? Steps = null,
    bool IncludeSpecial = false, bool LimitToWidth = true);

public sealed record ImpactOpening(string Id, string Skill, string? RemoveBuff = null,
    OpeningPush? Push = null, bool ExcludeSelfImpact = true)
{
    internal void Apply(BattleEngine engine, BattleState state, BattleUnit source, BattleUnit target, SkillInstance skill)
    {
        if (!source.IsAlive || !target.IsAlive || !BattleState.AreEnemies(source, target) ||
            ExcludeSelfImpact && skill.CanImpactSelf) return;
        if (RemoveBuff != null)
            engine.BuffResolver.Remove(state, source, source, b => b.Definition.Id == RemoveBuff);
        if (Push == null || !Push.IncludeSpecial && skill is SpecialSkillInstance ||
            Push.Source.Match(source.Character, source) == null ||
            !Probability.RollChance(engine.RandomService, Push.Chance)) return;

        var start = target.Position;
        if (state.GetUnitAt(start) != target || state.GetUnitAt(source.Position) != source) return;
        var dx = Math.Sign(start.X - source.Position.X);
        var dy = Math.Sign(start.Y - source.Position.Y);
        var limit = Push.LimitToWidth ? state.Grid.Width : Math.Max(state.Grid.Width, state.Grid.Height);
        var destination = start;
        for (int i = 0; i < Math.Min(Push.Steps ?? limit, limit); i++)
        {
            GridPosition next = new(destination.X + dx, destination.Y + dy);
            if (!state.Grid.IsWalkable(next) || state.IsOccupied(next)) break;
            destination = next;
        }
        if (destination != start) BattleEngine.TryRelocateByEffect(state, target, destination);
    }
}

// Thresholds and MP rate are basis points. Compare before truncating the amount actually spent.
public sealed record HitDefence(double ParryChance, int MpRate, int GaugeLoss, int AboveMaxHp = 0,
    int? AtLeastHp = null, string? ConsumeTurn = null)
{
    internal bool Eligible(BattleUnit source, BattleUnit target, SkillInstance skill, int amount) =>
        BattleState.AreEnemies(source, target) && !skill.CanImpactSelf && !target.HasBuff(BattleContentIds.Stun) &&
        ((long)amount * 10000 > (long)target.MaxHp * AboveMaxHp ||
         AtLeastHp is int floor && (long)amount * 10000 >= (long)target.Hp * floor);

    internal bool TryParry(BattleEngine engine, BattleState state, BattleUnit target, int amount, string id)
    {
        long price = (long)amount * MpRate;
        if (target.SpendableMp * 10000L < price || !Probability.RollChance(engine.RandomService, ParryChance))
            return false;
        int cost = (int)(price / 10000);
        if (cost > 0) BattleResourceResolver.SpendMp(state, target, cost, null, id);
        if (ConsumeTurn != null) engine.BuffResolver.Reduce(state, target, target, ConsumeTurn, 0, 1);
        return true;
    }
}
