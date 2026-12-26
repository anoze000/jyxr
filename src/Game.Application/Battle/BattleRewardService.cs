using System.Collections.Immutable;
using Game.Core;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Story;

namespace Game.Application;

public sealed record BattleRewardPreview(int Wins, int Claims, bool Limited, ImmutableArray<BattlePrize> Expected);

public sealed class BattleRewardService(GameSession session)
{
    internal void Restore(GameState state, IReadOnlyList<Guid>? keys, GameProfile profile)
    {
        if (keys == null) return;
        if (!session.Capabilities.UsesRewards || keys.Any(session.Payments.Issuing))
            throw new InvalidDataException("奖励尚未提交，或缺少 battle.modes 1.11。");
        state.Rewards.Load(profile.Rewards.Resolve(keys).Snapshot());
    }

    public BattleRewardPreview Preview(string entryId)
    {
        var entry = session.ContentRepository.BattleEntries[entryId];
        if (!session.Capabilities.UsesRewards || entry.Rewards is not { } policy)
            throw new InvalidOperationException("入口未启用奖励。");
        var book = policy.Scope == "profile" ? session.Profile.Rewards : session.State.Rewards;
        var (wins, claims) = book.Tally(entry, session.State.Adventure.Round);
        bool limited = policy.Limit <= claims;
        return new(wins, claims, limited, limited ? [] :
            [.. policy.Grants.Where(g => !g.First || wins == 0)]);
    }

    public BattleRewardRecord? Find(BattleSettlementReference key) =>
        session.Profile.Rewards.Find(key.ChallengeId) is { } row && row.Reference == key ? row : null;

    // Only the story host owns the terminal route. A reference supplied by content cannot grant anything.
    internal BattleRewardRecord Settle(BattleChallenge run, BattleSettlementReference key)
    {
        var entry = run.Entry;
        var state = session.State;
        if (!run.OwnsSettlement(key) || run.Id != key.ChallengeId || key.EntryId != entry.Id || key.OptionId != entry.OptionId ||
            entry.Rewards is not { } policy || entry.Statistics != null &&
            state.LastBattleReport?.Find(key)?.Outcome != BattleOutcome.Win)
            throw new InvalidOperationException("挑战奖励与战果不匹配。");
        if (session.Profile.Rewards.Find(run.Id) is { } old)
            return old.Reference == key ? old : throw new InvalidOperationException("本次挑战已结算。");

        var plan = Preview(entry.Id);
        int round = state.Adventure.Round;
        session.Payments.BeginReward(run.Id);
        // Materialize every draw before any notifications, then apply in declaration order.
        var prizes = plan.Expected.Select(prize =>
        {
            if (prize.Pool is not { } pool) return prize;
            var drop = WeightedRandomSelector.Select(pool, d => d.Weight, session.RandomService);
            return prize with { Id = drop.Item, Amount = drop.Item == null ? 0 : drop.Amount };
        }).ToArray();
        var lines = ImmutableArray.CreateBuilder<RewardLine>(prizes.Length);
        foreach (var grant in prizes)
        {
            lines.Add(Apply(grant));
            if (!ReferenceEquals(state,session.State) || !session.Payments.Issuing(run.Id))
                throw new InvalidOperationException("奖励结算已过期。");
        }
        bool counted = !plan.Limited && (policy.Count == "win" || lines.Any(l => l.Actual > 0));
        var receipt = new BattleRewardRecord(key, policy.Scope, round, plan.Wins == 0, plan.Limited,
            counted, lines.MoveToImmutable());
        session.Profile.Rewards.Append(receipt);
        state.Rewards.Append(receipt);
        state.SetCurrentReward(receipt);
        if (policy.Show && session.History.Enabled)
            session.History.Add(new(session.Display.Ui("challenge.title"), Describe(receipt)), pending: true);
        return receipt;
    }

    private RewardLine Apply(BattlePrize prize)
    {
        var state = session.State;
        var id = prize.Id;
        var amount = prize.Amount;
        RewardLine Line(int actual, string reason = "granted") => new(prize.Kind,id,amount,actual,reason);
        switch (prize.Kind)
        {
            case "silver":
                state.Currency.AddSilver(amount);
                session.Events.Publish(new CurrencyChangedEvent());
                return Line(amount);
            case "drop" when id == null:
                return Line(0, "empty");
            case "item" or "drop":
                var item = session.ContentRepository.GetItem(id!);
                if (!state.Inventory.CanAddItem(item,amount)) throw new InvalidOperationException(session.Display.Ui("challenge.bag_full"));
                session.InventoryService.AddItem(item,amount);
                return Line(amount);
            case "unlock":
                return session.ProfileService.UnlockAchievement(id!) ? Line(1) : Line(0,"unlocked");
            case "skillCap":
                var caps = session.SkillMaxLevelPolicy;
                bool external = session.ContentRepository.TryGetExternalSkill(id!,out var skill);
                int max = external ? caps.GetExternalSkillMaxLevel(id!) : caps.GetInternalSkillMaxLevel(id!);
                bool fixedCurve = external ? skill!.Mastery != null :
                    session.ContentRepository.GetInternalSkill(id!).Mastery != null;
                int gain = fixedCurve ? 0 : Math.Min(session.Config.AbsoluteSkillMaxLevel - max, amount);
                if (gain > 0) session.ProfileService.AddSkillMaxLevelBonus(id!,gain);
                return Line(gain, gain < amount ? "cap" : "granted");
            case "experience":
                var best = id == "best" ? state.LastBattleReport?.Rank().Best?.Participant : null;
                id = id == "best" ? best is { Member: true } ? best.Character : null :
                    state.Party.Members.FirstOrDefault()?.Id;
                if (id == null || !state.Party.TryGetMember(id, out var actor) ||
                    best != null && actor.Definition.Id != best.Definition) return Line(0,"absent");
                int before = actor.Experience;
                session.CharacterService.GainExperience(id,amount);
                int actual = checked(actor.Experience - before);
                return Line(actual, actual == 0 ? "noGain" : "granted");
            default: throw new InvalidOperationException("未知奖励种类。");
        }
    }

    public string Describe(BattleRewardRecord row) =>
        new Formatters.ChallengeFormatter(session).Receipt(row, "；") + "。";
}

internal sealed class BattleRewardQueries(GameSession session)
{
    [ExpressionFunction("battle_wins")]
    public int Wins(string entry) => session.BattleRewards.Preview(entry).Wins;
    [ExpressionFunction("battle_claims")]
    public int Claims(string entry) => session.BattleRewards.Preview(entry).Claims;
    [ExpressionFunction("battle_granted")]
    public int Granted(string entry, string kind, string id) =>
        session.State.CurrentReward is { } row && row.Reference.EntryId == entry
            ? row.Lines.Where(l => l.Kind == kind && (l.Id ?? "") == id).Sum(l => l.Actual) : 0;
}

internal sealed partial class ApplicationStoryRuntimeHost
{
    private async ValueTask SettleAsync(BattleChallenge run, BattleSettlementReference key, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsExecutionActive) return;
        var receipt = _session.BattleRewards.Settle(run,key);
        if (!run.Entry.Rewards!.Show) return;
        // The receipt contains content labels, not story expressions.
        using var request = _session.Execution.BeginRequest("battle_reward",token);
        var tally = _session.BattleRewards.Preview(run.Entry.Id);
        var dialogue = new DialogueContext(_session.Display.Ui("challenge.title"),
            _session.Display.Ui("challenge.summary", key.OptionId, tally.Wins, tally.Claims) +
            _session.BattleRewards.Describe(receipt));
        await request.WaitAsync(_externalHost.DialogueAsync(dialogue, request.Token));
        if (!IsExecutionActive && !ReferenceEquals(_session.State, _executionState)) return;
        token.ThrowIfCancellationRequested();
        if (!request.IsCurrent || !request.Complete("completed"))
            throw new OperationCanceledException("挑战结算展示已失效。", request.Token);
    }
}
