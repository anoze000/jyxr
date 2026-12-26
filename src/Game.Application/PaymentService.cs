using Game.Core.Model;
using Game.Core.Persistence;

namespace Game.Application;

// A story and its nested calls share one rollback point. Outside a story the shop
// commits synchronously, before any change notification can re-enter the session.
public sealed class PaymentService(GameSession session)
{
    private readonly List<(string Key, Guid Stamp)> _pending = [];
    private Action<SaveGame, GameProfileRecord>? _persist;
    private int _balanceBeforePayment;
    private GameProfileRecord? _beforeRewards;
    private readonly List<Guid> _rewardIds = [];
    public bool Pending => _pending.Count != 0 || _beforeRewards != null;

    internal bool Issuing(Guid id) => _rewardIds.Contains(id);
    internal void BeginReward(Guid id)
    {
        if (!session.Execution.InExecution || session.Execution.IsTerminal || Issuing(id))
            throw new InvalidOperationException("需要有效且未结算的挑战。");
        _beforeRewards ??= GameProfileRecord.Create(session.Profile);
        _rewardIds.Add(id);
    }
    public void BindPersistence(Action<SaveGame, GameProfileRecord> store) =>
        _persist = store ?? throw new ArgumentNullException(nameof(store));

    internal void Validate(IReadOnlyDictionary<string, Guid>? receipts, GameProfile profile)
    {
        if (receipts == null) return;
        var paid = profile.PaymentSnapshot();
        if (!session.Capabilities.Supports(Mods.ModCapabilities.Payments) || paid == null ||
            receipts.Any(p => p.Value == Guid.Empty || paid.GetValueOrDefault(p.Key) != p.Value ||
                _pending.Any(row => row.Key == p.Key)))
            throw new InvalidDataException("存档付款凭据与当前档案不一致，或缺少 economy.payments。");
    }

    internal bool CanPay(string key, int gold) =>
        session.Capabilities.Supports(Mods.ModCapabilities.Payments) && !session.Execution.IsTerminal &&
        !session.Profile.HasPayment(key) && gold >= 0 && session.Profile.CanSpendYuanbao(gold);

    internal void Charge(string key, int gold)
    {
        if (!CanPay(key, gold)) throw new InvalidOperationException("付款已处理或余额不足。");
        if (!session.Execution.InExecution) throw new InvalidOperationException("付款需要可恢复的执行检查点。");
        if (_pending.Count == 0) _balanceBeforePayment = session.Profile.Yuanbao;
        var stamp = Guid.NewGuid();
        session.Profile.RegisterPayment(key, stamp);
        session.State.RecordPayment(key, stamp);
        session.Profile.SpendYuanbao(gold);
        _pending.Add((key, stamp));
        if (session.History.Enabled)
            session.History.Add(new(session.Display.Ui("narrative.payment"), session.Display.Ui("narrative.gold_paid", gold)), pending: true);
    }

    internal void Commit()
    {
        if (!Pending) return;
        _persist?.Invoke(session.SaveGameService.CaptureSave(),
            session.ModState.WithPendingMemories(GameProfileRecord.Create(session.Profile)));
        session.History.FinishReceipts(true);
        _pending.Clear();
        _beforeRewards = null;
        _rewardIds.Clear();
    }

    internal void Rollback()
    {
        if (!Pending) return;
        session.History.FinishReceipts(false);
        foreach (var entry in _pending)
        {
            session.Profile.ReversePayment(entry.Key, entry.Stamp);
            session.State.ForgetPayment(entry.Key);
        }
        if (_pending.Count != 0) session.Profile.SetYuanbao(_balanceBeforePayment);
        if (_beforeRewards is { } prior)
        {
            session.Profile.SetSkillMaxLevelBonuses(prior.SkillMaxLevelBonuses!);
            session.Profile.SetConsumedSkillMaxLevelKeys(prior.ConsumedSkillMaxLevelKeys!);
            session.Profile.SetUnlockedAchievementIds(prior.UnlockedAchievementIds);
            foreach (var id in _rewardIds)
            {
                session.Profile.Rewards.Remove(id);
                session.State.Rewards.Remove(id);
            }
            _beforeRewards = null;
            _rewardIds.Clear();
        }
        _pending.Clear();
    }
}
