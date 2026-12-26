using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

internal sealed partial class GrowthCommands
{
    [StoryCommand("growth_choose")]
    public async ValueTask Choose(string actor, string group, string result, CancellationToken cancellationToken = default)
    {
        using var request = session.Execution.BeginRequest("growth_choose", cancellationToken);
        var state = request.State;
        Dictionary<string, ExpressionValue> Fields(string code, string key) => new()
        {
            [result] = ExpressionValue.FromString(code),
            [result + "_key"] = ExpressionValue.FromString(key)
        };
        void Finish(string code, string key = "")
        {
            if (request.Complete(code)) variables.PublishReceipt(Fields(code, key));
        }
        variables.ValidateReceipt(Fields("", ""));
        if (!state.Party.TryGetMember(actor, out var c) || c.Growth?.Choices is not { } options)
        { Finish("missing"); return; }
        if (c.Selection(group) is { } prior) { Finish("owned", prior); return; }
        var round = state.Adventure.Round;
        var bag = state.Inventory;
        var revision = state.Party.MembershipRevision;
        var level = c.Level;
        var points = c.UnspentStatPoints;
        var template = c.GrowTemplateId;
        var entries = options.Where(o => o.Group == group && level >= o.MinLevel && round >= o.Round).ToArray();
        if (entries.Length == 0) { Finish("empty"); return; }
        bool Current() => state.Party.MembershipRevision == revision && state.Party.TryGetMember(actor, out var current) &&
            c == current && c.Level == level && state.Adventure.Round == round && bag == state.Inventory &&
            c.UnspentStatPoints == points && c.GrowTemplateId == template && c.Selection(group) == null;
        var menu = entries.Select((o, i) => new ChoiceOptionView(i, o.Label)).ToList();
        menu.Add(new(entries.Length, session.Display.Ui("choice.cancel")));
        var index = await request.WaitAsync(host.ChooseOptionAsync(
            new ChoiceContext("", session.Display.Ui("narrative.growth", session.Display.Name(c)), menu) { CancelIndex = entries.Length }, request.Token));
        if (!request.IsCurrent) return;
        if (index == entries.Length) { Finish("cancelled"); return; }
        if ((uint)index >= entries.Length) throw new InvalidOperationException("成长选择越界。");
        if (!Current()) { Finish("stale"); return; }

        var option = entries[index];
        var credit = c.Credit(option.Credit);
        var cap = session.CharacterService.Capacity(c, option.Template == "" ? template : option.Template);
        var gift = option.Gift == "" ? null : session.ContentRepository.GetItem(option.Gift);
        var stats = (option.Stats ?? []).ToDictionary(p => p.Key, p => c.GetBaseStat(p.Key));
        string? Rejection()
        {
            if (option.Points > points || option.Spend > credit) return "insufficient";
            if (option.Template != "" && c.Growth.RejectOverflow && cap.Overflow) return "capacity";
            if (gift != null && !bag.CanAddItem(gift, option.Quantity)) return "full";
            foreach (var (stat, amount) in option.Stats ?? [])
            {
                long next = (long)stats[stat] + amount;
                if (next > int.MaxValue || CharacterResourceLimitPolicy.IsBaseResourceStat(stat) &&
                    next > session.CharacterResourceLimitPolicy.GetMaxHpMp()) return "capacity";
            }
            return null;
        }
        if (Rejection() is { } reason) { Finish(reason); return; }
        var lines = new List<string> { $"{session.Display.Name(c)} · {option.Label}" };
        if (option.Template != "")
            lines.Add(session.Display.Ui("narrative.template", session.Display.Name(session.ContentRepository.GetGrowTemplate(option.Template)),
                cap.External, cap.Internal) +
                (cap.Overflow ? session.Display.Ui("narrative.overflow") : ""));
        foreach (var (stat, amount) in option.Stats ?? [])
            lines.Add(session.Display.Ui("narrative.base", session.Display.Stat(stat), stats[stat], stats[stat] + amount));
        if (option.Points > 0) lines.Add($"{session.Display.Ui("narrative.points")} {points} → {points - option.Points}");
        if (option.Spend > 0) lines.Add($"{option.Credit} {credit} → {credit - option.Spend}");
        if (gift != null) lines.Add(session.Display.Ui("narrative.gift", session.Display.Name(gift), option.Quantity));
        var accept = await request.WaitAsync(host.ChooseOptionAsync(new ChoiceContext("", string.Join("，", lines),
            [new ChoiceOptionView(0, session.Display.Ui("choice.confirm")), new ChoiceOptionView(1, session.Display.Ui("choice.cancel"))]) { CancelIndex = 1 }, request.Token));
        if (!request.IsCurrent) return;
        if (accept != 0) { Finish("cancelled"); return; }
        variables.ValidateReceipt(Fields("", ""));
        if (!Current() || credit != c.Credit(option.Credit) || stats.Any(p => c.GetBaseStat(p.Key) != p.Value) ||
            cap != session.CharacterService.Capacity(c, option.Template == "" ? template : option.Template))
        { Finish("stale"); return; }
        if (Rejection() is { } rejected) { Finish(rejected); return; }
        c.ApplyGrowthChoice(option);
        if (gift != null) bag.AddItem(gift, option.Quantity);
        if (session.History.Enabled)
        {
            var changes = stats.Select(p => ReadingHistory.Difference(session.Display, session.Display.Stat(p.Key),
                p.Value, c.GetBaseStat(p.Key))).ToList();
            if (option.Points > 0) changes.Add(ReadingHistory.Difference(session.Display, session.Display.Ui("narrative.points"), points, c.UnspentStatPoints));
            if (option.Spend > 0) changes.Add(ReadingHistory.Difference(session.Display, option.Credit, credit, c.Credit(option.Credit)));
            if (gift != null) changes.Add(session.Display.Ui("narrative.gift", session.Display.Name(gift), option.Quantity));
            session.History.Add(new(session.Display.Ui("narrative.chosen"), $"{session.Display.Name(c)} · {option.Label}", string.Join("，", lines),
                changes.Count == 0 ? null : string.Join("，", changes)));
        }
        Finish("applied", option.Id);
        if (request.IsCurrent) session.Events.Publish(new CharacterChangedEvent(actor));
        if (gift != null && request.IsCurrent) session.Events.Publish(new InventoryChangedEvent());
    }
}
