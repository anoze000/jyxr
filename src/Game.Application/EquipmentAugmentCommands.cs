using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

internal sealed class EquipmentAugmentCommands(
    GameSession session, IRuntimeHost host, StoryVariableMutationService variables)
{
    [StoryCommand(Mods.ModCapabilities.AugmentCommand)]
    public async ValueTask Augment(
        string result, int silver, double chance, int maxGroups, bool payOnFailure = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(silver);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxGroups);
        if (!double.IsFinite(chance) || chance is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(chance));
        variables.ValidateTextResult(result);
        using var request = session.Execution.BeginRequest("augment_equipment", cancellationToken);
        var state = request.State;
        var inventory = state.Inventory;
        var currency = state.Currency;
        var factory = state.EquipmentInstanceFactory;
        var round = state.Adventure.Round;
        var entries = inventory.Entries.Where(static e => e.Definition is EquipmentDefinition gear &&
            EquipmentRefinementService.IsRefinableSlot(gear.SlotType)).ToArray();

        void Finish(string code)
        {
            if (request.Complete(code)) variables.Assign(result, ExpressionValue.FromString(code));
        }
        if (entries.Length == 0)
        {
            Finish("empty");
            return;
        }

        var quotes = entries.Select(e => new Quote(e, e.Revision, Quantity(e), Affixes(e).ToArray())).ToArray();
        var selected = await request.WaitAsync(EquipmentRefinementService.SelectEquipmentAsync(
            host, entries, EquipmentSelectionPurpose.Augmentation, request.Token));
        if (!request.IsCurrent) return;
        variables.ValidateTextResult(result);
        if (selected is null)
        {
            Finish("cancelled");
            return;
        }

        var quote = quotes.Single(q => ReferenceEquals(q.Entry, selected));
        request.Ticket.Target = selected is EquipmentInstanceInventoryEntry item ? item.Equipment.Id : $"stack:{selected.EntryNumber}";
        request.Ticket.Revision = quote.Revision;
        bool Current() => selected.Revision == quote.Revision && ReferenceEquals(inventory, state.Inventory) && ReferenceEquals(currency, state.Currency) &&
            ReferenceEquals(factory, state.EquipmentInstanceFactory) && state.Adventure.Round == round &&
            inventory.ContainsEntry(selected) &&
            Quantity(selected) == quote.Quantity && Affixes(selected).SequenceEqual(quote.Affixes);
        if (!Current())
        {
            Finish("stale");
            return;
        }

        var groups = EquipmentAffixGroups.Group(quote.Affixes);
        if (groups.Count >= maxGroups)
        {
            Finish("full");
            return;
        }
        var gear = (EquipmentDefinition)selected.Definition;
        var options = EquipmentRandomAffixGenerator.GetEligibleOptions(gear, session.ContentRepository, round,
            groups.Select(static g => g.Affixes).ToArray());
        if (options.Length == 0)
        {
            Finish("no_pool");
            return;
        }
        if (!state.Currency.CanSpendSilver(silver))
        {
            Finish("insufficient");
            return;
        }

        bool CannotSplit() => selected is StackInventoryEntry &&
            (inventory.NextEntryNumber == long.MaxValue || factory.NextNumber == long.MaxValue);
        if (CannotSplit())
        {
            Finish("full");
            return;
        }
        var prompt = session.Display.Ui("bag.augment_prompt", session.Display.Name(gear), chance * 100, silver,
            payOnFailure ? session.Display.Ui("bag.pay_fail") : session.Display.Ui("bag.free_fail"));
        var choice = await request.WaitAsync(host.ChooseOptionAsync(new ChoiceContext("", prompt,
            [new ChoiceOptionView(0, session.Display.Ui("bag.confirm")), new ChoiceOptionView(1, session.Display.Ui("bag.cancel"))]), request.Token));
        if (!request.IsCurrent) return;
        variables.ValidateTextResult(result);
        if (choice == 1)
        {
            Finish("cancelled");
            return;
        }
        if (choice != 0) throw new InvalidOperationException("装备确认返回了无效的选项。");
        if (!Current())
        {
            Finish("stale");
            return;
        }
        if (!state.Currency.CanSpendSilver(silver))
        {
            Finish("insufficient");
            return;
        }
        if (CannotSplit())
        {
            Finish("full");
            return;
        }
        var success = chance == 1 || (chance > 0 && session.RandomService.NextDouble() < chance);
        if (success)
        {
            var roll = EquipmentRandomAffixGenerator.RollEligibleOption(options, gear,
                session.ContentRepository, round, session.RandomService);
            if (selected is EquipmentInstanceInventoryEntry instance)
            {
                instance.Equipment.ReplaceExtraAffixes(quote.Affixes.Concat(roll.Affixes));
            }
            else
            {
                var equipment = state.EquipmentInstanceFactory.Create(gear, roll.Affixes);
                inventory.AddEquipmentInstance(equipment);
                inventory.RemoveItem(gear);
            }
        }
        var paid = silver > 0 && (success || payOnFailure);
        if (paid) state.Currency.SpendSilver(silver);
        Finish(success ? "changed" : paid ? "failed_paid" : "failed");
        if (paid && request.IsCurrent) session.Events.Publish(new CurrencyChangedEvent());
        if (success && request.IsCurrent) session.Events.Publish(new InventoryChangedEvent());
    }

    private static int Quantity(InventoryEntry entry) => entry is StackInventoryEntry stack ? stack.Quantity : 1;
    private static IReadOnlyList<AffixDefinition> Affixes(InventoryEntry entry) =>
        entry is EquipmentInstanceInventoryEntry item ? item.Equipment.ExtraAffixes : [];

    private sealed record Quote(InventoryEntry Entry, long Revision, int Quantity, AffixDefinition[] Affixes);
}
