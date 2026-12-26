using Game.Core.Affix;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

// A reaction is an effect of the current cast, never a second skill command.
public sealed record BattleCastSource(string Caster, string Character, string SelectionKey,
    string BaseSkill, string ResolvedSkill, string SourceSkill, string? Lender, string? Equipment, string? Derived)
{
    internal static BattleCastSource Capture(BattleUnit unit, SkillInstance selected, SkillInstance resolved) =>
        new(unit.Id, unit.Character.Id, selected.SelectionKey, selected.Id, resolved.Id, selected.SourceSkillId,
            selected.Loan?.LenderSkill?.Owner.Id, (selected as SpecialSkillInstance)?.SourceEquipmentId,
            (selected as SpecialSkillInstance)?.DerivedKey);
}

public sealed record BattleChainRule(int MaxDepth = 8, int MaxRules = 32)
{
    public void Validate(HookAffix hook)
    {
        if (MaxDepth is < 1 or > BattleState.MaxEffectDepth || MaxRules is < 1 or > 128)
            throw new InvalidOperationException("chain 要求 maxDepth 在 1–64 且 maxRules 在 1–128。");
        if (hook.Timing == HookTiming.BeforeSkillCost || hook.Effects.Count is < 1 or > 8)
            throw new InvalidOperationException("chain 需要 1–8 个效果，不能用于费用预览。");
    }
}

public sealed record BattleChainStep(BattleExecutionScope Scope, string Stage, long Delivered,
    IReadOnlyList<string> Recipients);

public sealed record BattleChainDecision(long Root, long? Parent, long? Node, int Depth, string Owner,
    AffixOrigin Origin, string? Provider, int AffixOrder, BattleCastSource? Cast,
    IReadOnlyList<BattleChainStep> Steps);

public sealed record BattleEffectLink(long Root, long Node, long? Effect, long? Hit, long? ParentHit);

// One ledger for the entire synchronous tree. A returned sibling stays visited until the root unwinds.
internal sealed class BattleEffectChain
{
    private readonly HashSet<HookAttempt> _visited;
    private readonly int _depthLimit;
    private readonly int _ruleLimit;
    private readonly List<BattleChainStep> _steps = [];
    private readonly BattleHookContext _context;
    private readonly ActiveHookEntry _entry;
    private readonly BattleEffectChain? _parent;

    internal long Root { get; }
    internal long Node { get; }
    internal int Depth { get; }
    internal string? Stop { get; private set; }

    private BattleEffectChain(BattleHookContext context, ActiveHookEntry entry, long node,
        BattleChainRule rule, BattleEffectChain? parent)
    {
        _context = context;
        _entry = entry;
        _parent = parent;
        Node = node;
        Root = parent?.Root ?? node;
        Depth = (parent?.Depth ?? 0) + 1;
        _depthLimit = Math.Min(rule.MaxDepth, parent?._depthLimit ?? int.MaxValue);
        _ruleLimit = Math.Min(rule.MaxRules, parent?._ruleLimit ?? int.MaxValue);
        _visited = parent?._visited ?? [];
    }

    internal static string? Enter(BattleHookContext context, ActiveHookEntry entry, HookAttempt key,
        BattleChainRule rule)
    {
        var state = context.State;
        var parent = state.Chain;
        if (state.AtEffectLimit || parent != null && parent.Depth >= Math.Min(parent._depthLimit, rule.MaxDepth))
            return "depth";
        if (parent != null && parent._visited.Contains(key)) return "repeated";
        if (parent != null && parent._visited.Count >= Math.Min(parent._ruleLimit, rule.MaxRules)) return "budget";
        var frame = new BattleEffectChain(context, entry, state.NextChainNode(), rule, parent);
        frame._visited.Add(key);
        state.Chain = frame;
        context.Chain = frame;
        return null;
    }

    internal void Leave()
    {
        _context.State.Chain = _parent;
        _context.Chain = null;
    }

    internal bool IsCurrent()
    {
        if (Stop != null) return false;
        if (_context.Engine.RuleWindows is IBattleEventWindows { IsCurrent: false }) Stop = "expired";
        else if (!BattleHookRunner.IsCurrent(_context, _entry) || !_context.State.IsCastSourceCurrent())
            Stop = "withdrawn";
        return Stop == null;
    }

    internal void Record(string stage, long actual, IReadOnlyList<BattleUnit> targets) =>
        _steps.Add(new(_context.State.CurrentExecutionScope!, stage, actual, targets.Select(t => t.Id).ToArray()));

    internal static BattleChainDecision Describe(BattleHookContext context, ActiveHookEntry entry)
    {
        var frame = context.Chain;
        var parent = frame == null ? context.State.Chain : frame._parent;
        return new(frame?.Root ?? parent?.Root ?? 0, parent?.Node, frame?.Node,
            (parent?.Depth ?? 0) + 1, context.Unit.Id, entry.Origin,
            entry.Provider?.Id ?? entry.BuffInstance?.SourceUnitId, entry.AffixOrder,
            context.State.CastSource, frame?._steps.ToArray() ?? []);
    }
}
