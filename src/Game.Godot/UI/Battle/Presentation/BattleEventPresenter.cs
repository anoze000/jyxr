using System.Globalization;
using System.Runtime.CompilerServices;
using Game.Application.Formatters;
using System.Linq;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model.Skills;
using Game.Godot.Audio;
using GameRoot = Game.Godot.Game;

namespace Game.Godot.UI.Battle;

internal sealed class BattleEventPresenter(
    BattleBoardView board,
    BattleLogDrawer logDrawer,
    Func<BattleState?> stateProvider,
    Func<BattleMessage, bool> schedule)
{
    private const string RestSfxId = "音效.休息";

    private readonly GameRoot.StateOwner _owner = GameRoot.CaptureOwner();
    private readonly ConditionalWeakTable<BattleMessage, object> _delivered = new();
    private int _generation;

    private readonly ConditionalWeakTable<BattleMessage, HashSet<SoundEvent>> _sounds = new();

    internal SoundResult PlaySound(BattleMessage message, SoundContext context)
    {
        var state = stateProvider();
        if (state == null || !_owner.IsAlive(board) || !GameRoot.ContentRepository.Sounds.Enabled) return default;
        var played = _sounds.GetOrCreateValue(message);
        if (!played.Add(context.Event) || _quiet) return new(true, true);
        int generation = _generation;
        var unit = state.TryGetUnit(message.UnitId);
        long? life = unit?.LifeGeneration;
        bool Current() => generation == _generation && ReferenceEquals(state, stateProvider()) &&
            ReferenceEquals(unit, state.TryGetUnit(message.UnitId)) && unit?.LifeGeneration == life;
        return GameRoot.Audio.Present(board, context with { Actor = unit?.Character.Definition.Id }, Current);
    }

    private bool _quiet;
    internal void WithoutEffects(Action show)
    {
        bool prior = _quiet;
        _quiet = true;
        try { show(); }
        finally { _quiet = prior; }
    }

    public void Clear()
    {
        _generation++;
        _delivered.Clear();
        _sounds.Clear();
        logDrawer.Clear();
    }

    public Action Deferred(BattleMessage message)
    {
        int generation = _generation;
        var battle = stateProvider();
        return () =>
        {
            if (_owner.IsAlive(board) && generation == _generation && ReferenceEquals(battle, stateProvider()))
                PresentImmediate(message);
        };
    }

    public void AppendMessages(IReadOnlyList<BattleMessage> messages)
    {
        foreach (var message in messages)
            if (!schedule(message)) PresentImmediate(message);
    }

    public void PresentImmediate(BattleMessage message)
    {
        var state = stateProvider();
        if (state is null || !_owner.IsAlive(board)) return;

        if (!_delivered.TryAdd(message, message)) return;
        if (message is BattleCue cue)
        {
            if (_quiet) return;
            if (cue.Kind == BattleCueKind.SpeechRequested && !string.IsNullOrWhiteSpace(cue.Speech?.Text))
            {
                PlaySound(cue, new(SoundEvent.Speech));
                board.PlaySpeech(cue.UnitId, cue.DisplayText(GameRoot.Display, cue.Speech.Text));
            }
            else if (cue.Kind == BattleCueKind.FloatTextRequested && !string.IsNullOrWhiteSpace(cue.FloatText?.Text))
                board.PlayFloatText(cue.UnitId, cue.DisplayText(GameRoot.Display, cue.FloatText.Text), cue.FloatText.Style);
            return;
        }

        if (message is not BattleFact fact) return;

        var sound = SoundContext.FromFact(fact, null) is { } context ? PlaySound(fact, context) : default;
        var unitName = state.TryGetUnit(fact.UnitId) is { } sourceUnit ? GameRoot.Display.Name(sourceUnit.Character) : fact.UnitId;
        var feedback = GameRoot.ContentRepository.Feedback.Enabled
            ? new BattleFeedbackFormatter(GameRoot.ContentRepository, RuleTextView.Formatter(logDrawer))
                .Committed(fact, unitName) : null;
        if (feedback?.Log is { } line) AppendLog(line);
        if (!_quiet && feedback?.Float is { } custom) board.PlayFloatText(fact.UnitId, custom, feedback.Style);
        var output = new FactOutput(board, logDrawer, feedback, _quiet);
        switch (fact.Kind)
        {
            case BattleFactKind.SkillCast when fact.SkillCast is { } skill:
                var skillName = BattleFeedbackFormatter.CastName(GameRoot.ContentRepository, GameRoot.Display, skill);
                output.Float(fact.UnitId, skillName, ResolveSkillStyle(skill));
                output.Log(skill.IsLegend
                    ? GameRoot.Display.Ui("battle.legend_cast", unitName, skillName)
                    : GameRoot.Display.Ui("battle.cast", unitName, skillName));
                break;
            case BattleFactKind.SkillCooldownsReset:
                output.Float(fact.UnitId, GameRoot.Display.Ui("battle.reset"), BattleFloatTextStyle.Beneficial);
                output.Log(GameRoot.Display.Ui("battle.reset_log", unitName, ResolveTalentName(fact.Detail)));
                break;
            case BattleFactKind.DamageRouted when fact.Route is { } route:
                output.Log(GameRoot.Display.Ui("battle.route", unitName, route.Parts.Sum(p => p.Assigned), route.Parts.Sum(p => p.Actual), route.Remaining));
                break;
            case BattleFactKind.DamageAbsorbed when fact.Absorption is { } absorb:
                output.Log(GameRoot.Display.Ui("battle.absorb", unitName, absorb.Pool == "mp" ? GameRoot.Display.Ui("battle.mp") : GameRoot.Display.Ui("battle.shield"), absorb.Spent, absorb.Prevented));
                break;
            case BattleFactKind.ResourceSettled when fact.Flow is { } flow:
                var resourceName = flow.Resource == "hp" ? GameRoot.Display.Ui("battle.hp") : GameRoot.Display.Ui("battle.mp");
                var limit = flow.LimitMoved > 0 ? GameRoot.Display.Ui("battle.limit", flow.LimitMoved) : "";
                var overflow = flow.Overflow > 0 ? GameRoot.Display.Ui("battle.overflow", flow.Overflow) : "";
                if (flow.Mode == "lower")
                    output.Log(GameRoot.Display.Ui("battle.decrease", unitName, resourceName, flow.LimitMoved));
                else if (flow.Mode == "limit")
                    output.Log(GameRoot.Display.Ui("battle.transfer", unitName, resourceName, flow.LimitMoved));
                else
                    output.Log(GameRoot.Display.Ui("battle.receive", unitName, resourceName, flow.Received, limit, overflow));
                break;
            case BattleFactKind.HpIntervened when fact.Intervention is { } guard:
                output.Log(GameRoot.Display.Ui("battle.guard", unitName, guard.HpSet, guard.DamageSet));
                break;
            case BattleFactKind.FormNotified when fact.FormNotice is { } notice:
                var form = state.TryGetUnit(fact.UnitId)?.Character.GetInternalSkills().FirstOrDefault(s => s.IsEquipped)?
                    .GetFormSkills()
                    .FirstOrDefault(f => f.Id == notice.FormId && f.Name == notice.Name);
                output.Log(GameRoot.Display.Ui("battle.form", unitName,
                    form == null ? notice.Name : GameRoot.Display.Name(form), notice.HitCount, notice.Cooldown));
                break;
            case BattleFactKind.Damaged:
                PresentDamage(output, fact, unitName);
                break;
            case BattleFactKind.BuffApplied:
                var applied = ResolveBuffName(fact.Detail);
                output.Float(fact.UnitId, applied, ResolveBuffStyle(fact.Detail));
                if (fact.BuffChange is { } change)
                {
                    var verb = change.Outcome switch { "refreshed" => GameRoot.Display.Ui("battle.refresh"), "replaced" => GameRoot.Display.Ui("battle.replace"), _ => GameRoot.Display.Ui("battle.grant") };
                    output.Log(GameRoot.Display.Ui("battle.buff", unitName, verb, applied, change.Level, change.RemainingTurns));
                }
                else output.Log(GameRoot.Display.Ui("battle.buff_added", unitName, applied));
                break;
            case BattleFactKind.BuffUnchanged when fact.BuffChange?.Outcome == "immune":
                output.Log(GameRoot.Display.Ui("battle.immune", unitName, ResolveBuffName(fact.Detail)));
                break;
            case BattleFactKind.BuffResisted:
                var resisted = ResolveBuffName(fact.Detail);
                output.Float(fact.UnitId, GameRoot.Display.Ui("battle.resist"), BattleFloatTextStyle.Beneficial);
                output.Log(GameRoot.Display.Ui("battle.resist_log", unitName, resisted));
                break;
            case BattleFactKind.BuffRemoved:
                if (fact.BuffChange is { } removed)
                {
                    if (removed.Outcome == "replaced") break;
                    var why = removed.Outcome switch
                    {
                        "expired" => GameRoot.Display.Ui("battle.expire"), "dispelled" => GameRoot.Display.Ui("battle.dispel"), "depleted" => GameRoot.Display.Ui("battle.depleted"),
                        "sourceLost" => GameRoot.Display.Ui("battle.source_lost"), _ => GameRoot.Display.Ui("battle.end")
                    };
                    output.Log(GameRoot.Display.Ui("battle.buff_end", unitName, ResolveBuffName(fact.Detail), why));
                }
                output.Float(fact.UnitId, GameRoot.Display.Ui("battle.removed", ResolveBuffName(fact.Detail)), BattleFloatTextStyle.Beneficial);
                break;
            case BattleFactKind.BuffReduced when fact.BuffReduction is { } reduction:
                var reducedBuff = ResolveBuffName(reduction.BuffId);
                var reductions = new List<string>();
                if (reduction.LevelReduction > 0)
                    reductions.Add(GameRoot.Display.Ui("battle.levels_lost", reduction.LevelReduction));
                if (reduction.DurationReduction > 0)
                    reductions.Add(GameRoot.Display.Ui("battle.turns_lost", reduction.DurationReduction));
                var reductionText = string.Join("，", reductions);
                output.Float(
                    fact.UnitId,
                    $"{reducedBuff}：{reductionText}",
                    BattleFloatTextStyle.Beneficial);
                output.Log(GameRoot.Display.Ui("battle.reduced", unitName, reducedBuff, reductionText));
                break;
            case BattleFactKind.Healed:
                PresentResourceChange(output, fact, BattleFloatTextStyle.Recovery, "+");
                break;
            case BattleFactKind.Lifesteal when fact.Lifesteal is { Amount: > 0 } lifesteal:
                output.Float(fact.UnitId, GameRoot.Display.Ui("battle.drain", lifesteal.Amount), BattleFloatTextStyle.Recovery);
                output.Log(GameRoot.Display.Ui("battle.drain_log", unitName, lifesteal.Amount));
                break;
            case BattleFactKind.MpDamaged:
                PresentResourceChange(output, fact, BattleFloatTextStyle.Mana, "-");
                break;
            case BattleFactKind.MpRecovered:
                PresentResourceChange(output, fact, BattleFloatTextStyle.Mana, "+");
                break;
            case BattleFactKind.RageChanged:
                PresentSignedResourceChange(output, fact, BattleFloatTextStyle.Energy, GameRoot.Display.Ui("battle.rage"));
                break;
            case BattleFactKind.ActionGaugeChanged:
                PresentActionGaugeChange(output, fact);
                break;
            case BattleFactKind.Rested:
                PresentRest(output, fact, unitName, _quiet || sound.Sfx);
                break;
            case BattleFactKind.ItemUsed:
                if (!_quiet && !sound.Sfx) AudioManager.Instance.PlaySfx("音效.恢复类物品");
                var itemName = ResolveItemName(fact.Detail);
                output.Float(fact.UnitId, itemName, BattleFloatTextStyle.Normal);
                output.Log(GameRoot.Display.Ui("battle.used", unitName, itemName));
                break;
            case BattleFactKind.ActionSkipped:
                var reason = fact.DisplayText(GameRoot.Display, ResolveBuffName(fact.Detail));
                output.Float(fact.UnitId, GameRoot.Display.Ui("battle.affected", reason), BattleFloatTextStyle.Harmful);
                output.Log(GameRoot.Display.Ui("battle.skipped", unitName, reason));
                break;
            case BattleFactKind.SkillLeveledUp when fact.SkillExperience is { } experience:
                var skillLabel = BattleFeedbackFormatter.SkillName(GameRoot.ContentRepository, GameRoot.Display,
                    experience.SkillKind, experience.SkillId, experience.SkillName);
                output.Float(
                    fact.UnitId,
                    experience.SkillKind == SkillKind.Internal
                        ? GameRoot.Display.Ui("battle.internal_up", skillLabel)
                        : GameRoot.Display.Ui("battle.external_up", skillLabel),
                    BattleFloatTextStyle.Recovery);
                break;
            case BattleFactKind.CharacterLeveledUp when fact.CharacterExperience is not null:
                var growth = fact.CharacterExperience;
                var learnerName = GameRoot.State.Party.TryGetCharacter(growth.CharacterId, out var learner)
                    && learner.Name == growth.CharacterName ? GameRoot.Display.Name(learner) : growth.CharacterName;
                var label = state.TryGetUnit(fact.UnitId)?.Character.Id == growth.CharacterId
                    ? GameRoot.Display.Ui("battle.level_up") : GameRoot.Display.Ui("battle.learner_up", learnerName);
                output.Float(fact.UnitId, label, BattleFloatTextStyle.Recovery);
                break;
            case BattleFactKind.DefeatPrevented:
                if (fact.Life is { } rescue)
                    output.Log(GameRoot.Display.Ui("battle.rescue", unitName, rescue.HpAfter));
                else output.Log(GameRoot.Display.Ui("battle.survive", unitName, ResolveTalentName(fact.Detail)));
                break;
            case BattleFactKind.UnitRevived when fact.Life is { } returned:
                output.Log(GameRoot.Display.Ui("battle.revive_log", unitName, returned.HpAfter));
                output.Float(fact.UnitId, GameRoot.Display.Ui("battle.revive"), BattleFloatTextStyle.Recovery);
                break;
            case BattleFactKind.UnitDefeated:
                output.Log(GameRoot.Display.Ui("battle.defeat", unitName));
                break;
            case BattleFactKind.FieldTriggered:
                output.Log(GameRoot.Display.Ui("battle.event", fact.Detail));
                break;
            case BattleFactKind.FieldPhaseChanged:
                output.Log(GameRoot.Display.Ui("battle.phase", fact.Detail));
                break;
            case BattleFactKind.ReinforcementArrived:
                output.Log(GameRoot.Display.Ui("battle.reinforce", unitName));
                break;
            case BattleFactKind.ReinforcementBlocked:
                output.Log(GameRoot.Display.Ui("battle.blocked_entry", fact.Detail));
                break;
            case BattleFactKind.ScopedEffectGranted:
                output.Log(GameRoot.Display.Ui("battle.effect_on", fact.Detail));
                break;
            case BattleFactKind.ScopedEffectRemoved:
                output.Log(GameRoot.Display.Ui("battle.effect_off", fact.Detail));
                break;
        }
    }

    public void AppendLog(string text)
    {
        logDrawer.Append(text);
    }

    private void PresentDamage(FactOutput output, BattleFact fact, string unitName)
    {
        var damage = fact.Damage?.Amount ?? 0;
        var critical = damage > 0 && fact.Damage?.IsCritical == true;
        var extraStrike = string.Equals(fact.Detail, "extra_strike", StringComparison.Ordinal);
        if (!_quiet && damage > 0 && !string.Equals(fact.Damage?.SourceUnitId, fact.UnitId, StringComparison.Ordinal))
            board.PlayHit(fact.UnitId);
        output.Float(
            fact.UnitId,
            fact.Damage?.Stage is { Hit: true, Blocked: true } ? GameRoot.Display.Ui("battle.block", damage) :
            damage <= 0 && fact.Damage?.Stage?.Hit == true ? "0" :
            damage <= 0 ? "MISS" : extraStrike ? GameRoot.Display.Ui("battle.multi", damage) : critical ? GameRoot.Display.Ui("battle.critical", damage) : $"-{damage}",
            critical ? BattleFloatTextStyle.Critical : BattleFloatTextStyle.Normal);
        output.Log(extraStrike
            ? GameRoot.Display.Ui("battle.multi_damage", unitName, damage)
            : critical ? GameRoot.Display.Ui("battle.critical_damage", unitName, damage) : GameRoot.Display.Ui("battle.damage", unitName, damage));
    }

    private static void PresentRest(FactOutput output, BattleFact fact, string unitName, bool customSound)
    {
        var hp = fact.Rest?.Hp ?? 0;
        var mp = fact.Rest?.Mp ?? 0;
        output.Log(GameRoot.Display.Ui("battle.rest", unitName));
        if (hp > 0)
        {
            output.Float(fact.UnitId, $"+{hp}", BattleFloatTextStyle.Recovery);
            output.Log(GameRoot.Display.Ui("battle.rest_hp", unitName, hp));
        }
        if (mp > 0)
        {
            output.Float(fact.UnitId, $"+{mp}", BattleFloatTextStyle.Mana);
            output.Log(GameRoot.Display.Ui("battle.rest_mp", unitName, mp));
        }
        if (!customSound && (hp > 0 || mp > 0)) AudioManager.Instance.PlaySfx(RestSfxId);
    }

    // Replace only the configured channel; hits, audio and other default effects still run.
    private readonly record struct FactOutput(BattleBoardView Board, BattleLogDrawer Drawer, BattleFeedback? Feedback, bool Quiet)
    {
        public void Log(string message)
        {
            if (Feedback?.Log == null) Drawer.Append(message);
        }

        public void Float(string unit, string message, BattleFloatTextStyle style)
        {
            if (!Quiet && Feedback?.Float == null) Board.PlayFloatText(unit, message, style);
        }
    }

    private static BattleFloatTextStyle ResolveSkillStyle(BattleSkillCastInfo skill) =>
        skill.IsLegend
            ? BattleFloatTextStyle.Special
            : skill.ResolvedSkillKind switch
            {
                SkillKind.Special => BattleFloatTextStyle.Special,
                SkillKind.Internal => BattleFloatTextStyle.Mana,
                _ => BattleFloatTextStyle.Normal,
            };

    private static void PresentResourceChange(FactOutput output, BattleFact fact, BattleFloatTextStyle style, string prefix)
    {
        if (TryResolveAmount(fact.Detail, out var amount) && amount != 0)
            output.Float(fact.UnitId, $"{prefix}{Math.Abs(amount)}", style);
    }

    private static void PresentSignedResourceChange(FactOutput output, BattleFact fact, BattleFloatTextStyle style, string resourceName)
    {
        if (TryResolveAmount(fact.Detail, out var amount) && amount != 0)
            output.Float(fact.UnitId, $"{resourceName}{amount:+#;-#;0}", style);
    }

    private static void PresentActionGaugeChange(FactOutput output, BattleFact fact)
    {
        if (!double.TryParse(
                fact.Detail,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out var amount) || Math.Abs(amount) <= double.Epsilon)
        {
            return;
        }

        output.Float(
            fact.UnitId,
            GameRoot.Display.Ui("battle.gauge", $"{amount:+0.#;-0.#;0}"),
            BattleFloatTextStyle.Energy);
    }

    private static bool TryResolveAmount(string? detail, out int amount)
    {
        var value = string.IsNullOrWhiteSpace(detail)
            ? null
            : detail[(detail.LastIndexOf(':') + 1)..];
        return int.TryParse(value, CultureInfo.InvariantCulture, out amount);
    }

    private static BattleFloatTextStyle ResolveBuffStyle(string? id) =>
        !string.IsNullOrWhiteSpace(id) &&
        GameRoot.ContentRepository.TryGetBuff(id, out var definition) &&
        !definition.IsDebuff
            ? BattleFloatTextStyle.Beneficial
            : BattleFloatTextStyle.Harmful;

    private static string ResolveBuffName(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return GameRoot.Display.Ui("battle.status");
        return GameRoot.ContentRepository.TryGetBuff(id, out var definition) ? GameRoot.Display.Name(definition) : id;
    }

    private static string ResolveItemName(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return GameRoot.Display.Ui("battle.item_label");
        return GameRoot.ContentRepository.TryGetItem(id, out var definition) ? GameRoot.Display.Name(definition) : id;
    }

    private static string ResolveTalentName(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return GameRoot.Display.Ui("battle.talent");
        return GameRoot.ContentRepository.TryGetTalent(id, out var definition) ? GameRoot.Display.Name(definition) : id;
    }

}
