using Game.Application.Formatters;
using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Story;

namespace Game.Application;

internal sealed class ForgeCommands(GameSession session, IRuntimeHost host, StoryVariableMutationService variables)
{
    [StoryCommand("forge_equipment")]
    public async ValueTask Forge(string recipe, string result, string actor = "", CancellationToken cancellationToken = default)
    {
        using var request = session.Execution.BeginRequest("forge_equipment", cancellationToken);
        var state = request.State;
        var bag = state.Inventory;
        var money = state.Currency;
        var factory = state.EquipmentInstanceFactory;
        var round = state.Adventure.Round;
        var membership = state.Party.MembershipRevision;
        var content = session.ContentRepository;
        var rule = content.GetItems().OfType<EquipmentDefinition>().SelectMany(g => g.Recipes)
            .SingleOrDefault(r => r.Id == recipe);
        string target = "", before = "", after = "";
        int silver = 0, quantity = 0, gold = 0, attempts = 0;
        string quote = "";
        Dictionary<string, ExpressionValue> Fields(string code)
        {
            var fields = new Dictionary<string, ExpressionValue>
            {
                [result] = ExpressionValue.FromString(code),
                [result + "_instance"] = ExpressionValue.FromString(target),
                [result + "_silver"] = ExpressionValue.FromNumber(silver),
                [result + "_material"] = ExpressionValue.FromNumber(quantity),
                [result + "_before"] = ExpressionValue.FromString(before),
                [result + "_after"] = ExpressionValue.FromString(after)
            };
            if (rule?.Offers != null)
            {
                fields[result + "_yuanbao"] = ExpressionValue.FromNumber(gold);
                fields[result + "_attempts"] = ExpressionValue.FromNumber(attempts);
                fields[result + "_offer"] = ExpressionValue.FromString(quote);
            }
            return fields;
        }
        void Finish(string code)
        {
            if (request.Complete(code)) variables.PublishReceipt(Fields(code));
        }

        variables.ValidateReceipt(Fields(""));
        if (rule == null) { Finish("missing"); return; }
        var gear = content.GetEquipment(rule.Item);
        if (rule.Offers != null && !session.Capabilities.Supports(Mods.ModCapabilities.Refining))
        { Finish("unsupported"); return; }
        ForgeOffer[]? Eligible(EquipmentInstance? source, int level) =>
            rule.Offers?.Where(o => o.Matches(source == null ? 0 : EquipmentAffixGroups.Count(source.ExtraAffixes),
                source?.Rank ?? 0, round, gear.Level, level)).ToArray();
        CharacterInstance? wearer = null;
        EquipmentInstance? item;
        InventoryEntry? selected = null;
        long revision;
        if (actor != "")
        {
            if (!state.Party.TryGetMember(actor, out wearer) ||
                wearer.GetEquipment(gear.SlotType) is not { } equipped || equipped.Definition.Id != gear.Id)
            { Finish("missing"); return; }
            item = equipped;
            revision = item.Revision;
        }
        else
        {
            var entries = bag.Entries.Where(e => e.Definition.Id == gear.Id).ToArray();
            if (entries.Length == 0) { Finish("empty"); return; }
            if (rule.Offers != null)
            {
                entries = entries.Where(e =>
                {
                    var unit = (e as EquipmentInstanceInventoryEntry)?.Equipment;
                    int count = unit == null ? 0 : EquipmentAffixGroups.Count(unit.ExtraAffixes);
                    return Eligible(unit, 0)!.Length > 0 && (rule.Mode switch
                    {
                        "append" => count < rule.MaxGroups,
                        "replace" => count <= rule.MaxGroups,
                        _ => (unit?.Rank ?? 0) == rule.FromRank
                    });
                }).ToArray();
                if (entries.Length == 0) { Finish("ineligible"); return; }
            }
            var revisions = entries.ToDictionary(e => e, e => e.Revision);
            selected = await request.WaitAsync(EquipmentRefinementService.SelectEquipmentAsync(
                host, entries, EquipmentSelectionPurpose.Augmentation, request.Token));
            if (!request.IsCurrent) return;
            if (selected == null) { Finish("cancelled"); return; }
            item = (selected as EquipmentInstanceInventoryEntry)?.Equipment;
            revision = revisions[selected];
        }
        var wearerLevel = wearer?.Level ?? 0;
        var offers = Eligible(item, wearerLevel);
        if (offers is { Length: 0 }) { Finish("ineligible"); return; }
        var equipmentRevision = wearer?.EquipmentRevision;
        bool Current() => request.IsCurrent && state.Inventory == bag && state.Currency == money &&
            state.EquipmentInstanceFactory == factory && state.Adventure.Round == round &&
            (selected != null ? bag.ContainsEntry(selected) && selected.Revision == revision :
            state.Party.MembershipRevision == membership && state.Party.TryGetMember(actor, out var current) &&
            current == wearer && (offers == null || current.Level == wearerLevel) && current.EquipmentRevision == equipmentRevision && current.GetEquipment(gear.SlotType) == item && item?.Revision == revision);
        if (!Current()) { Finish("stale"); return; }
        request.Ticket.Target = target = item?.Id ?? $"stack:{selected!.EntryNumber}";
        request.Ticket.Revision = revision;
        var original = item?.ExtraAffixes.ToArray() ?? [];
        var groups = EquipmentAffixGroups.Group(original);
        var rank = item?.Rank ?? 0;
        string Describe(IReadOnlyList<AffixDefinition> affixes) =>
            string.Join("、", AffixFormatter.FormatEquipmentLinesCn(affixes, content, session.Display));
        // These values are durable DSL receipt fields. Only the live menu follows the display language.
        string Receipt(int stage, IReadOnlyList<AffixDefinition> affixes) =>
            $"阶 {stage}：{string.Join("、", AffixFormatter.FormatEquipmentLinesCn(affixes, content))}";
        before = after = Receipt(rank, original);
        if (rule.Mode == "upgrade" && rank != rule.FromRank) { Finish("rank"); return; }
        if (rule.Mode == "append" && groups.Count + rule.Rolls > rule.MaxGroups ||
            rule.Mode == "replace" && groups.Count > rule.MaxGroups) { Finish("full"); return; }
        // Slot numbers are one-based group positions; an unmodified stack can receive its first group.
        EquipmentAffixGroup? replace = null;
        if (rule.Mode == "replace")
        {
            var slots = Enumerable.Range(1, Math.Max(1, groups.Count)).Except(rule.Locked ?? []).ToArray();
            if (slots.Length == 0) { Finish("locked"); return; }
            if (groups.Count > 0)
            {
                var options = slots.Select((slot, i) =>
                    new ChoiceOptionView(i, session.Display.Ui("craft.group", slot, Describe(groups[slot - 1].Affixes)))).ToList();
                options.Add(new(slots.Length, session.Display.Ui("choice.cancel")));
                var index = await request.WaitAsync(host.ChooseOptionAsync(new ChoiceContext("", session.Display.Ui("craft.select_group"),
                    options) { CancelIndex = slots.Length }, request.Token));
                if (!request.IsCurrent) return;
                if ((uint)index >= slots.Length) { Finish("cancelled"); return; }
                if (!Current()) { Finish("stale"); return; }
                replace = groups[slots[index] - 1];
            }
        }
        var material = rule.Material == "" ? null : content.GetItem(rule.Material);
        var kept = groups.Where(g => g != replace).Select(g => g.Affixes).ToList();
        EquipmentRandomAffixOptionDefinition[] Candidates() =>
            EquipmentRandomAffixGenerator.GetEligibleOptions(gear, content, round, kept, rule.Table);
        string? Reject()
        {
            if (item == null && (factory.NextNumber == long.MaxValue || bag.NextEntryNumber == long.MaxValue)) return "full";
            if (offers == null && (!money.CanSpendSilver(rule.Silver) || material != null && !bag.ContainsStack(material, rule.Quantity)))
                return "insufficient";
            if (rule.Table != "" && Candidates().Length == 0) return "no_pool";
            return null;
        }
        if (Reject() is { } error) { Finish(error); return; }
        string Cost(int fee, int count) => session.Display.Ui("craft.silver", fee) + (count == 0 ? "" : $"、{session.Display.Name(material!)} ×{count}");
        var operation = rule.Mode switch
        {
            "upgrade" => session.Display.Ui("craft.upgrade", rank + 1),
            "append" => session.Display.Ui("craft.append", rule.Rolls),
            _ => replace == null ? session.Display.Ui("craft.first") : session.Display.Ui("craft.replace", Describe(replace.Affixes))
        };
        var output = rule.Table != "" ? session.Display.Ui("craft.random") : rule.Targets != null ? session.Display.Ui("craft.target") : Describe(rule.Bonuses());
        var title = $"{(wearer == null ? "" : session.Display.Name(wearer))}【{session.Display.Name(gear)}】{operation}：{output}";
        string failure = "conflict";
        IReadOnlyList<AffixDefinition>? directed = null;
        IReadOnlyList<AffixDefinition>? Draft()
        {
            var draft = original.ToList();
            if (rule.Mode == "upgrade") return draft;
            if (replace != null) draft.RemoveRange(replace.StartIndex, replace.Count);
            var exclusions = kept.ToList();
            for (int i = 0; i < rule.Rolls; i++)
            {
                IReadOnlyList<AffixDefinition> next;
                if (rule.Table == "") next = directed ?? rule.Bonuses();
                else
                {
                    var choices = EquipmentRandomAffixGenerator.GetEligibleOptions(gear, content, round, exclusions, rule.Table);
                    if (choices.Length == 0) { failure = "no_pool"; return null; }
                    next = EquipmentRandomAffixGenerator.RollEligibleOption(choices, gear, content,
                        round, session.RandomService).Affixes;
                }
                draft.InsertRange(replace?.StartIndex ?? draft.Count, next);
                exclusions.Add(next);
            }
            return EquipmentAffixGroups.Count(draft) == exclusions.Count ? draft : null;
        }

        IReadOnlyList<AffixDefinition>? selectedDraft;
        string code;
        if (offers != null)
        {
            var targets = rule.Targets?.Where(p => kept.All(g => !g.OfType<StatModifierAffix>().Any(a => a.Stat == p.Key)))
                .ToDictionary();
            var chooser = new ForgeSelection(session, host, request, Current, Describe, material);
            var decision = await chooser.Select(offers, title, original, Draft, targets,
                (stat, amount) => directed = [new StatModifierAffix(stat, ModifierValue.Add(amount))]);
            if (!request.IsCurrent) return;
            variables.ValidateReceipt(Fields(""));
            if (!Current()) { Finish("stale"); return; }
            code = decision.Code;
            selectedDraft = decision.Draft;
            (silver, gold, quantity) = decision.Fee;
            (attempts, quote) = (decision.Attempts, decision.Offer);
            if (gold > 0) session.Payments.Charge($"forge:{recipe}:{Guid.NewGuid():N}", gold);
        }
        else
        {
            var prompt = session.Display.Ui("craft.confirm", title, rule.Chance * 100,
                Cost(rule.Silver, rule.Quantity), Cost(rule.FailureSilver, rule.FailureQuantity));
            var accept = await request.WaitAsync(host.ChooseOptionAsync(new ChoiceContext("", prompt,
                [new ChoiceOptionView(0, session.Display.Ui("choice.confirm")), new ChoiceOptionView(1, session.Display.Ui("choice.cancel"))]) { CancelIndex = 1 }, request.Token));
            if (!request.IsCurrent) return;
            variables.ValidateReceipt(Fields(""));
            if (accept != 0) { Finish("cancelled"); return; }
            if (!Current()) { Finish("stale"); return; }
            if (Reject() is { } rejected) { Finish(rejected); return; }
            var success = rule.Chance == 1 || rule.Chance > 0 && session.RandomService.NextDouble() < rule.Chance;
            selectedDraft = success ? Draft() : null;
            if (success && selectedDraft == null) { Finish(failure); return; }
            if (rule.Mode != "upgrade" && selectedDraft?.SequenceEqual(original) == true) { Finish("unchanged"); return; }
            silver = success ? rule.Silver : rule.FailureSilver;
            quantity = success ? rule.Quantity : rule.FailureQuantity;
            code = success ? "changed" : silver > 0 || quantity > 0 ? "failed_paid" : "failed";
        }
        if (rule.Mode != "upgrade" && selectedDraft?.SequenceEqual(original) == true) code = "unchanged";
        bool changed = code == "changed";
        if (changed)
        {
            var draft = selectedDraft!;
            after = Receipt(rule.Mode == "upgrade" ? rank + 1 : rank, draft);
            var outputItem = item ?? factory.Create(gear);
            if (rule.Mode == "upgrade") outputItem.Upgrade(rule);
            else outputItem.ReplaceExtraAffixes(draft);
            if (item == null)
            {
                bag.AddEquipmentInstance(outputItem);
                bag.RemoveItem(gear);
            }
            target = outputItem.Id;
            wearer?.RebuildSnapshot();
        }
        if (silver > 0) money.SpendSilver(silver);
        if (quantity > 0) bag.RemoveItem(material!, quantity);
        Finish(code);
        if (request.IsCurrent && gold > 0) session.Events.Publish(new ProfileChangedEvent());
        if (request.IsCurrent && silver > 0) session.Events.Publish(new CurrencyChangedEvent());
        if (request.IsCurrent && (quantity > 0 || changed && wearer == null)) session.Events.Publish(new InventoryChangedEvent());
        if (request.IsCurrent && changed && wearer != null) session.Events.Publish(new CharacterChangedEvent(actor));
    }
}
