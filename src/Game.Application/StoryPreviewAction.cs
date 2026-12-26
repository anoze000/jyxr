using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

// The private quote is never placed on a public option row. All quantities here are authoritative.
internal sealed record StoryPreviewAction(OptionAction Rule, TableCommands.Quote? Order, int Fee, int Slots,
    int? Chance, bool? Met, int Success, int Failure, string? Blocked, long Start)
{
    internal static StoryPreviewAction Plan(GameSession session, ReadingConditionFrame frame, OptionAction rule)
    {
        int Read(ButtonChoice<int> value) => value.Select(frame.Evaluate);
        var order = rule.Exchange is { } e
            ? TableCommands.Plan(session, e.Table, Read(e.Level), e.Actor, e.Quantity, e.Once)
            : null;
        var clock = session.State.Clock;
        var balance = session.State.Currency.Silver;
        int slots = Read(rule.Slots), fee = Read(rule.Fee), success = Read(rule.SuccessSilver), failure = Read(rule.FailureSilver);
        int? chance = rule.Check?.Chance?.Select(frame.Evaluate);
        bool? met = rule.Check?.Condition is { } key ? frame.Evaluate(key) : null;
        long start = slots > 0 ? (long)clock.TotalDays * ClockState.TimeSlotsPerDay + (int)clock.TimeSlot : 0;
        string? blocked = order is { Payable: false } ? order.Status
            : fee > balance ? "funds"
            : (long)balance - fee + (chance switch { 0 => failure, null or 100 => success, _ => Math.Max(success, failure) }) > int.MaxValue ? "full"
            : (start + slots) / ClockState.TimeSlotsPerDay > int.MaxValue ? "clock"
            : met == false ? "requirement" : null;
        return new(rule, order, fee, slots, chance, met, success, failure, blocked, start);
    }

    // Preflight every receipt field before the first random draw, time change or debit.
    internal string? Commit(GameSession session, StoryVariableMutationService variables,
        Dictionary<string, ExpressionValue> receipt, PublicPreview display, out string? actual)
    {
        if (Blocked != null) throw new InvalidOperationException("该行动当前不可提交。");
        var name = Rule.Result;
        var fields = Order == null ? new Dictionary<string, ExpressionValue>
        {
            [name] = ExpressionValue.FromString("applied"),
            [name + "_silver"] = ExpressionValue.FromNumber(Fee),
            [name + "_gain"] = ExpressionValue.FromNumber(0)
        } : TableCommands.Fields(name, Order);
        fields.Add(name + "_slots", ExpressionValue.FromNumber(Slots));
        foreach (var (key, value) in fields)
            if (!receipt.TryAdd(key, value)) throw new InvalidOperationException($"选项收据与菜单结果重名：{key}。");
        variables.ValidateReceipt(receipt);
        bool passed = Chance is not int chance || chance == 100 ||
            chance > 0 && session.RandomService.NextInt(0, 100) < chance;
        var state = session.State;
        int gain = passed ? Success : Failure;
        actual = null;
        if (Order != null) actual = TableCommands.Apply(session, Order, display);
        else
        {
            if (Fee > 0) state.Currency.SpendSilver(Fee);
            if (gain > 0) state.Currency.AddSilver(gain);
            receipt[name] = ExpressionValue.FromString(passed ? "applied" : "failed");
            receipt[name + "_gain"] = ExpressionValue.FromNumber(gain);
            if (session.History.Enabled)
            {
                var lines = new List<string>();
                if (display.Cost != null) lines.Add(session.Display.Ui("choice.pay", Fee));
                if ((passed ? display.Outcome : display.Failure) != null) lines.Add(session.Display.Ui("choice.silver", gain));
                if (lines.Count > 0) actual = string.Join("，", lines);
            }
        }
        if (Slots != 0) state.Clock.AdvanceTimeSlots(Slots);
        if (session.History.Enabled && display.Time != null)
            actual = (actual == null ? "" : actual + "，") + session.Display.Ui("choice.hours", Slots);
        variables.PublishReceipt(receipt);
        if (Order != null) TableCommands.Notify(session, state, Order.Row);
        else if (state == session.State && (Fee != 0 || gain != 0))
            session.Events.Publish(new CurrencyChangedEvent());
        if (state == session.State && Slots != 0) session.Events.Publish(new ClockChangedEvent());
        return display.Receipt(passed, session.Display);
    }
}
