using Game.Core;
using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed partial class BattleUnit
{
    public const int MaxRage = CharacterInstance.MaxBattleRage;

    private readonly List<BattleBuffInstance> _buffs = [];
    private IReadOnlyList<BattleBuffInstance>? _activeBuffs;
    private readonly HashSet<string> _disabledSkillIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _abilityUsageCounts = new(StringComparer.Ordinal);
    private BattleEffectProjectionResolver? _projectionResolver;
    private AffixProjection? _localProjection;

    public BattleUnit(
        string id,
        CharacterInstance character,
        int team,
        GridPosition position,
        BattleFacing facing = BattleFacing.Right,
        int? hp = null,
        int? mp = null,
        int rage = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(character);
        ArgumentOutOfRangeException.ThrowIfNegative(rage);

        Id = id;
        Character = character;
        Team = team;
        Position = position;
        Facing = facing;
        AiType = character.AiType;

        var initialMaxHp = MaxHp;
        var initialMaxMp = MaxMp;
        Hp = EntryResource(hp, initialMaxHp, StatType.MaxHp);
        Mp = EntryResource(mp, initialMaxMp, StatType.MaxMp);
        Rage = Math.Clamp(rage, 0, MaxRage);
    }

    // Character and skill definitions are read-only during a forecast. Combat state is private.
    private BattleUnit(BattleUnit source, GridPosition position)
    {
        Id = source.Id;
        IsReinforcement = source.IsReinforcement;
        Character = source.Character;
        Team = source.Team;
        Position = position;
        Facing = source.Facing;
        AiType = source.AiType;
        (Hp, Mp, Rage, ActionGauge) = (source.Hp, source.Mp, source.Rage, source.ActionGauge);
        (ItemCooldown, LastUsedSkillId) = (source.ItemCooldown, source.LastUsedSkillId);
        (LifeGeneration, HasFallen, DefeatSerial) = (source.LifeGeneration, source.HasFallen, source.DefeatSerial);
        (_hpLimitDelta, _mpLimitDelta) = (source._hpLimitDelta, source._mpLimitDelta);
        (_heldMp, _heldRage) = (source._heldMp, source._heldRage);
        _fieldModifiers = source._fieldModifiers;
        _disabledSkillIds.UnionWith(source._disabledSkillIds);
        foreach (var pair in source._abilityUsageCounts) _abilityUsageCounts.Add(pair.Key, pair.Value);
        foreach (var buff in source._buffs) _buffs.Add(buff.ForecastCopy());
    }

    internal BattleUnit ForecastCopy(GridPosition position) => new(this, position);

    public string Id { get; }

    public bool IsReinforcement { get; internal init; }

    public CharacterInstance Character { get; private set; }
    internal void BindTemporaryForm(CharacterInstance form)
    {
        Character = form;
        ClampResourcesToLimits();
    }

    public int Team { get; internal set; }

    public GridPosition Position { get; internal set; }

    public BattleFacing Facing { get; internal set; }

    public BattleAiType AiType { get; private set; }

    public int MaxHp => ResolveMaxHp();

    public int Hp { get; private set; }

    public int MaxMp => ResolveMaxMp();

    public int Mp { get; private set; }

    public int Rage { get; private set; }

    public double ActionSpeed => GetActionSpeed();

    public int MovePower => GetMovePower();

    public double ActionGauge { get; set; }

    public int ItemCooldown { get; private set; }

    public string? LastUsedSkillId { get; private set; }

    public bool IsAlive => Hp > 0 && !HasFallen;
    public long LifeGeneration { get; private set; }
    internal bool HasFallen { get; private set; }
    internal bool HasHeldCost => _heldMp != 0 || _heldRage != 0;

    internal void ConfirmDefeat()
    {
        HasFallen = true;
        Hp = 0;
        ActionGauge = 0;
    }

    // Calculate with the destination and post-return buffs without editing the live roster.
    // Only read from shared collections on this short-lived view.
    internal (int Hp, int Mp) QuoteRevival(GridPosition cell, ReviveEffect rule)
    {
        var view = (BattleUnit)MemberwiseClone();
        view.Position = cell;
        view.HasFallen = false;
        view.Hp = 1;
        if (!rule.KeepBuffs)
        {
            view._activeBuffs = [];
            view._localProjection = null;
        }
        var projection = Resolver.GetEffectiveProjection(view, returning: true);
        int Amount(StatType stat, int rate, int minimum)
        {
            var limit = (int)Math.Round(Character.ProjectStat(stat, projection, view, null));
            return (int)((long)Math.Max(minimum, limit) * rate / 10000);
        }
        int hp = Amount(StatType.MaxHp, rule.HpRate, 1);
        return hp == 0 ? default : (hp, Amount(StatType.MaxMp, rule.MpRate, 0));
    }

    internal void ReturnToBattle(GridPosition cell, ReviveEffect rule, (int Hp, int Mp) amounts)
    {
        if (!rule.KeepBuffs)
        {
            _buffs.Clear();
            InvalidateLocalBattleProjection();
        }
        Position = cell;
        HasFallen = false;
        (Hp, Mp) = amounts;
        Rage = rule.Rage;
        ActionGauge = 0;
        LifeGeneration++;
    }

    internal void WriteLife(int value) => Hp = Math.Clamp(value, 0, MaxHp);

    internal long DefeatSerial { get; private set; }

    public IReadOnlyList<BattleBuffInstance> Buffs => _buffs;

    // Hooks may replace or remove a buff while a timeline tick is iterating this snapshot.
    public IReadOnlyList<BattleBuffInstance> ActiveBuffs => _activeBuffs ??= _buffs.Count == 0
        ? Array.Empty<BattleBuffInstance>()
        : Array.AsReadOnly(_buffs.Where(static buff => !buff.IsExpired).ToArray());

    public IReadOnlySet<string> DisabledSkillIds => _disabledSkillIds;

    public IReadOnlyDictionary<string, int> AbilityUsageCounts => _abilityUsageCounts;

    public void SetAiType(BattleAiType aiType)
    {
        AiType = aiType;
    }

    public bool HasTrait(TraitId traitId) => _projectionResolver is null
        ? DetachedProjection.Traits.Contains(traitId)
        : Resolver.HasTrait(this, traitId);

    internal void BindProjectionResolver(BattleEffectProjectionResolver resolver) =>
        _projectionResolver = resolver ?? throw new ArgumentNullException(nameof(resolver));

    public void AddDisabledSkill(string skillId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        _disabledSkillIds.Add(skillId);
    }

    public bool RemoveDisabledSkill(string skillId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        return _disabledSkillIds.Remove(skillId);
    }

    public int GetAbilityUsageCount(string abilityId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(abilityId);
        return _abilityUsageCounts.GetValueOrDefault(abilityId);
    }

    public int RecordAbilityUsage(string abilityId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(abilityId);
        var count = checked(GetAbilityUsageCount(abilityId) + 1);
        _abilityUsageCounts[abilityId] = count;
        return count;
    }

    internal void ClampResourcesToLimits()
    {
        Hp = Math.Clamp(Hp, 0, MaxHp);
        Mp = Math.Clamp(Mp, 0, Math.Max(_heldMp, MaxMp));
    }

    // Held costs are not a debit: a pending self recovery still sees full MP.
    private int _heldMp;
    private int _heldRage;
    internal int HeldMp => _heldMp;
    private long _hpLimitDelta;
    private long _mpLimitDelta;

    // Rows are immutable; a new phase swaps the whole list, including during forecasts.
    private IReadOnlyList<FieldModifier> _fieldModifiers = [];

    internal bool HasFieldModifiers => _fieldModifiers.Count != 0;

    internal void SetFieldModifiers(IReadOnlyList<FieldModifier> rows) => _fieldModifiers = rows;

    internal bool FieldDisables(string id, string source)
    {
        foreach (var row in _fieldModifiers)
            if (row.DisabledSkills.Contains(id) || row.DisabledSources.Contains(source)) return true;
        return false;
    }

    internal double WithBattleLimit(StatType stat, double value, List<StatContribution>? changes)
    {
        if (_fieldModifiers.Count > 0)
        {
            long offset = 0;
            foreach (var row in _fieldModifiers) offset += row.Stats.GetValueOrDefault(stat);
            if (offset != 0)
            {
                var adjusted = Math.Clamp(value + offset, stat == StatType.MaxHp ? 1 : 0, int.MaxValue);
                changes?.Add(new("battle.field", Id, value, adjusted, []));
                value = adjusted;
            }
        }
        long delta = stat switch { StatType.MaxHp => _hpLimitDelta, StatType.MaxMp => _mpLimitDelta, _ => 0 };
        if (delta == 0) return value;
        var effective = Math.Clamp(value + delta, stat == StatType.MaxHp ? 1 : 0, int.MaxValue);
        changes?.Add(new("battle.limit", Id, value, effective, []));
        return effective;
    }

    internal void ChangeLimit(StatType stat, int delta, bool permanent, bool scaleCurrent)
    {
        bool hp = stat == StatType.MaxHp;
        int before = hp ? MaxHp : MaxMp;
        if (permanent)
        {
            Character.AddBaseStat(stat, delta);
            Character.ClampBattleResources();
        }
        else if (hp) _hpLimitDelta += delta;
        else _mpLimitDelta += delta;

        if (scaleCurrent && before > 0)
        {
            if (hp && IsAlive) Hp = (int)Math.Clamp((long)Hp * MaxHp / before, 1L, MaxHp);
            if (!hp) Mp = (int)Math.Clamp((long)Mp * MaxMp / before, _heldMp, Math.Max(_heldMp, MaxMp));
        }
        ClampResourcesToLimits();
    }

    internal int SpendableMp => Mp - _heldMp;

    internal void HoldSkillCost(int mp, int rage)
    {
        if (_heldMp != 0 || _heldRage != 0 || mp < 0 || rage < 0 || Mp < mp || Rage < rage)
            throw new InvalidOperationException("Cannot reserve skill cost.");
        (_heldMp, _heldRage) = (mp, rage);
    }

    internal void FinishSkillCost(bool charge)
    {
        if (charge)
        {
            Mp -= _heldMp;
            Rage -= _heldRage;
        }
        (_heldMp, _heldRage) = (0, 0);
        Mp = Math.Min(Mp, MaxMp);
    }

    public void SpendMp(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        if (SpendableMp < amount)
        {
            throw new InvalidOperationException($"Unit '{Id}' does not have enough MP.");
        }

        Mp -= amount;
    }

    public void SpendRage(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        if (Rage - _heldRage < amount)
        {
            throw new InvalidOperationException($"Unit '{Id}' does not have enough rage.");
        }

        Rage -= amount;
    }

    public int RestoreHp(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        if (HasFallen) return 0;
        var before = Hp;
        Hp = (int)Math.Min(MaxHp, (long)Hp + amount);
        return Hp - before;
    }

    public int RestoreMp(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        var before = Mp;
        Mp = (int)Math.Min(Math.Max(_heldMp, MaxMp), (long)Mp + amount);
        return Mp - before;
    }

    public int DamageMp(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        var before = Mp;
        Mp = Math.Max(_heldMp, Mp - amount);
        return before - Mp;
    }

    public void AddRage(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        Rage = (int)Math.Min(MaxRage, (long)Rage + amount);
    }

    public void SetRage(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        Rage = Math.Clamp(value, _heldRage, MaxRage);
    }

    public void SetActionGauge(double value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        ActionGauge = value;
    }

    public void AddItemCooldown(int cooldown)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cooldown);
        ItemCooldown = (int)Math.Min(int.MaxValue, (long)ItemCooldown + cooldown);
    }

    public void RecoverItemCooldown()
    {
        if (ItemCooldown > 0)
        {
            ItemCooldown--;
        }
    }

    public void RecordUsedSkill(string skillId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        LastUsedSkillId = skillId;
    }

    // A pre-damage rewrite is neither recovery nor a second hit. It cannot revive or defeat.
    internal void SetLivingHp(int amount)
    {
        if (!IsAlive || amount <= 0 || amount > MaxHp)
            throw new InvalidOperationException("战前改写生命必须在存活范围内。");
        Hp = amount;
    }

    public int TakeDamage(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        var before = Hp;
        Hp = Math.Max(0, Hp - amount);
        if (before > 0 && Hp == 0) DefeatSerial++;
        return before - Hp;
    }

    internal BattleBuffInstance? MatchingBuff(BuffDefinition definition, string sourceId) =>
        ActiveBuffs.FirstOrDefault(b => b.Definition.Id == definition.Id &&
            (definition.BuffRules?.PerSource != true || b.SourceUnitId == sourceId));

    internal BattleBuffInstance? CommitBuff(BattleBuffInstance request, string? mode,
        out BattleBuffInstance? previous, out BuffMerge plan)
    {
        previous = MatchingBuff(request.Definition, request.SourceUnitId);
        plan = request.Definition.BuffRules!.Plan(previous, request.Level, request.RemainingTurns, mode);
        if (!plan.Changed) return null;
        var applied = request.Configure(plan, previous);
        if (previous == null) _buffs.Add(applied);
        else _buffs[_buffs.IndexOf(previous)] = applied;
        InvalidateLocalBattleProjection();
        ClampResourcesToLimits();
        return applied;
    }

    public bool TryApplyBuff(BattleBuffInstance buff)
    {
        ArgumentNullException.ThrowIfNull(buff);
        if (buff.Definition.BuffRules != null)
            return CommitBuff(buff, null, out _, out _) != null;

        var existing = _buffs.FirstOrDefault(existingBuff =>
            string.Equals(existingBuff.Definition.Id, buff.Definition.Id, StringComparison.Ordinal));
        if (existing is not null &&
            !existing.IsExpired &&
            (buff.Level < existing.Level ||
             buff.Level == existing.Level && buff.RemainingTurns < existing.RemainingTurns))
        {
            return false;
        }

        if (existing is not null)
        {
            _buffs.Remove(existing);
        }

        _buffs.Add(buff);
        InvalidateLocalBattleProjection();
        ClampResourcesToLimits();
        return true;
    }

    public IReadOnlyList<BattleBuffInstance> RemoveBuffs(Func<BattleBuffInstance, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        var removed = _buffs
            .Where(predicate)
            .ToList();
        _buffs.RemoveAll(buff => removed.Contains(buff));
        if (removed.Count > 0)
        {
            InvalidateLocalBattleProjection();
        }
        ClampResourcesToLimits();
        return removed
            .Where(static buff => !buff.IsExpired)
            .ToList();
    }

    internal bool RemoveBuff(BattleBuffInstance buff)
    {
        ArgumentNullException.ThrowIfNull(buff);
        if (!_buffs.Remove(buff))
        {
            return false;
        }

        InvalidateLocalBattleProjection();
        ClampResourcesToLimits();
        return true;
    }

    public double GetStat(StatType statType) =>
        _projectionResolver is null
            ? Character.ProjectStat(statType, DetachedProjection, this, null)
            : Resolver.GetStat(this, statType);

    public StatReport ExplainStat(StatType stat) =>
        Character.ExplainStat(stat, _projectionResolver?.GetEffectiveProjection(this) ?? DetachedProjection, this);

    private int EntryResource(int? current, int maximum, StatType stat)
    {
        if (current == null) return maximum;
        if (Character.Definition.Rules?.ScaleOnEntry(Character, stat) == true)
        {
            int normal = Math.Max(0, (int)Math.Round(Character.GetStat(stat)));
            if (normal > 0 && current > 0)
                return (int)Math.Clamp((long)current.Value * maximum / normal, stat == StatType.MaxHp ? 1L : 0L, maximum);
        }
        return Math.Clamp(current.Value, 0, maximum);
    }

    public double GetWeaponBonusValue(WeaponType weaponType, double baseValue) =>
        _projectionResolver is null
            ? GetBucket(DetachedProjection.WeaponModifierBuckets, weaponType).Evaluate(baseValue)
            : Resolver.GetWeaponBonus(this, weaponType, baseValue);

    public int GetSkillTargetingValue(SkillInstance skill, SkillTargetingField field, int baseValue) =>
        (_projectionResolver?.GetEffectiveProjection(this) ?? DetachedProjection)
            .ResolveTargeting(skill, field, baseValue);

    public double GetActionSpeed()
    {
        if (HasTrait(TraitId.Ghost))
        {
            return 3.5d;
        }

        var speed = GetStat(StatType.Shenfa) / 100d + GetStat(StatType.Gengu) / 130d;
        speed = Math.Clamp(speed, 1d, 2.2d);
        speed += GetStat(StatType.Speed);

        if (TryGetBuff(BattleContentIds.Paralysis) is { Level: > 0 } paralysis)
        {
            speed -= paralysis.Level * 0.2d;
        }

        if (TryGetBuff(BattleContentIds.Swift) is { } swift)
        {
            speed += swift.Level * 0.2d;
        }

        speed = Math.Clamp(speed, 0.8d, 2.5d);
        if (HasBuff(BattleContentIds.Stun))
        {
            return 0d;
        }

        return speed;
    }

    public int GetMovePower()
    {
        if (HasTrait(TraitId.CannotMove))
        {
            return 0;
        }

        var movePower = 2;
        var shenfa = GetStat(StatType.Shenfa);
        if (shenfa > 100d)
        {
            movePower++;
        }

        if (shenfa > 180d)
        {
            movePower++;
        }

        if (shenfa > 250d)
        {
            movePower++;
        }

        movePower += (int)GetStat(StatType.Movement);
        return Math.Clamp(movePower, 1, 5);
    }

    public bool HasBuff(string buffId) => TryGetBuff(buffId) is not null;

    public BattleBuffInstance? TryGetBuff(string buffId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(buffId);

        var buffs = ActiveBuffs;
        for (var i = 0; i < buffs.Count; i++)
        {
            if (string.Equals(buffs[i].Definition.Id, buffId, StringComparison.Ordinal))
                return buffs[i];
        }
        return null;
    }

    internal IReadOnlyList<BattleBuffInstance> RemoveExpiredBuffs()
    {
        if (!_buffs.Exists(static buff => buff.IsExpired))
        {
            ClampResourcesToLimits();
            return [];
        }
        var expired = _buffs.FindAll(static buff => buff.IsExpired);
        _buffs.RemoveAll(static buff => buff.IsExpired);
        InvalidateLocalBattleProjection();
        ClampResourcesToLimits();
        return expired;
    }

    internal AffixProjection GetLocalBattleProjection() => _localProjection ??= AffixProjectionBuilder.Build(
        ActiveBuffs.SelectMany(buff =>
            buff.Definition.Affixes.Select((affix, order) => new ActiveAffixEntry(
                affix,
                new BuffAffixOrigin(buff.Definition.Id, buff.AppliedAtActionSerial)
                {
                    Instance = buff.Definition.BuffRules == null ? null : buff
                },
                Provider: null,
                SourceLevel: buff.Level,
                AffixOrder: order,
                SourceSequence: buff.AppliedAtActionSerial))));

    internal void InvalidateLocalBattleProjection()
    {
        _activeBuffs = null;
        _localProjection = null;
    }

    private BattleEffectProjectionResolver Resolver => _projectionResolver ??
        throw new InvalidOperationException($"Battle unit '{Id}' is not attached to a battle state.");

    private AffixProjection DetachedProjection =>
        ActiveBuffs.Count == 0
            ? Character.Projection.Affixes
            : AffixProjectionCombiner.Combine(Character.Projection.Affixes, GetLocalBattleProjection());

    private static ModifierBucket GetBucket<TKey>(IReadOnlyDictionary<TKey, ModifierBucket> buckets, TKey key)
        where TKey : notnull => buckets.TryGetValue(key, out var bucket) ? bucket : ModifierBucket.Empty;

    private int ResolveMaxHp() =>
        ResolvePositiveStat(StatType.MaxHp, 1);

    private int ResolveMaxMp() =>
        ResolvePositiveStat(StatType.MaxMp, 0);

    private int ResolvePositiveStat(StatType statType, int fallback)
    {
        var value = (int)Math.Round(GetStat(statType));
        return value > 0 ? value : fallback;
    }
}
