using Game.Core.Model.Character;
using Game.Core.Story;

namespace Game.Application;

internal sealed class GrowthQueries(GameSession session)
{
    [ExpressionFunction("growth_value")]
    public int Value(string actor, string key)
    {
        var c = session.State.Party.GetMember(actor);
        var cap = session.CharacterService.Capacity(c);
        return key switch
        {
            "external" => cap.External, "internal" => cap.Internal,
            "external_excess" => cap.ExternalExcess, "internal_excess" => cap.InternalExcess,
            "points" => c.UnspentStatPoints, "experience" => c.ExperienceProgress(session.Config.MaxLevel).CurrentExperience,
            _ when key.StartsWith("credit:", StringComparison.Ordinal) => c.Credit(key[7..]),
            _ => throw new InvalidOperationException($"未知成长查询 {key}。")
        };
    }
}

internal sealed partial class GrowthCommands(GameSession session, IRuntimeHost host, StoryVariableMutationService variables)
{
    [StoryCommand("breakthrough")]
    public async ValueTask Breakthrough(string actor, string result, CancellationToken cancellationToken = default)
    {
        variables.ValidateTextResult(result);
        using var request = session.Execution.BeginRequest("breakthrough", cancellationToken);
        var state = request.State;
        void Finish(string code)
        {
            if (request.Complete(code)) variables.Assign(result, ExpressionValue.FromString(code));
        }
        if (!state.Party.TryGetMember(actor, out var c) || c.Growth is not { } plan ||
            plan.Pending(c) is not { } gate || c.Level >= session.Config.MaxLevel)
        { Finish("missing"); return; }
        var membership = state.Party.MembershipRevision;
        var level = c.Level;
        var experience = c.Experience;
        var round = state.Adventure.Round;
        var bag = state.Inventory;
        var money = state.Currency;
        var item = gate.Item == "" ? null : session.ContentRepository.GetItem(gate.Item);
        bool Ready() => money.CanSpendSilver(gate.Silver) && (item == null || bag.ContainsStack(item, gate.Quantity));
        if (round < gate.Round || experience < plan.Minimum(level + 1)) { Finish("locked"); return; }
        if (!Ready()) { Finish("insufficient"); return; }
        var prompt = item == null
            ? session.Display.Ui("craft.growth", session.Display.Name(c), level + 1, gate.Silver)
            : session.Display.Ui("craft.growth_material", session.Display.Name(c), level + 1, gate.Silver,
                session.Display.Name(item), gate.Quantity);
        var choice = await request.WaitAsync(host.ChooseOptionAsync(new ChoiceContext("", prompt,
            [new ChoiceOptionView(0, session.Display.Ui("craft.breakthrough")), new ChoiceOptionView(1, session.Display.Ui("choice.cancel"))]) { CancelIndex = 1 }, request.Token));
        if (!request.IsCurrent) return;
        variables.ValidateTextResult(result);
        if (choice != 0) { Finish("cancelled"); return; }
        if (membership != state.Party.MembershipRevision || bag != state.Inventory || money != state.Currency || state.Adventure.Round != round ||
            !state.Party.TryGetMember(actor, out var current) || current != c || c.Level != level ||
            c.Experience != experience || plan.Pending(c) != gate) { Finish("stale"); return; }
        if (!Ready()) { Finish("insufficient"); return; }
        var change = c.BreakThrough(session.Config.MaxLevel);
        if (gate.Silver != 0) money.SpendSilver(gate.Silver);
        if (item != null) bag.RemoveItem(item, gate.Quantity);
        session.CharacterResourceLimitPolicy.ClampBaseResourceStats(c);
        c.ClampBattleResources();
        Finish("applied");
        if (request.IsCurrent) session.Events.Publish(new CharacterLeveledUpEvent(actor, level, change.NewLevel));
        if (request.IsCurrent) session.Events.Publish(new CharacterChangedEvent(actor));
        if (request.IsCurrent && gate.Silver != 0) session.Events.Publish(new CurrencyChangedEvent());
        if (request.IsCurrent && item != null) session.Events.Publish(new InventoryChangedEvent());
    }
}
