using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

// A selection is a single transaction. No mutable inventory object is handed to the
// chooser. Each offered price includes all costs, even on re-rolls.
internal sealed class ForgeSelection(GameSession session, IRuntimeHost host,
    SessionExecutionService.PendingStoryRequest request, Func<bool> current,
    Func<IReadOnlyList<AffixDefinition>, string> describe, ItemDefinition? material)
{
    public sealed record Decision(string Code, ForgeFee Fee, int Attempts = 0,
        IReadOnlyList<AffixDefinition>? Draft = null, string Offer = "");
    private static Decision Reject(string code) => new(code, new());

    private string Cost(ForgeFee cost)
    {
        var parts = new List<string>();
        if (cost.Silver > 0) parts.Add(session.Display.Ui("craft.silver", cost.Silver));
        if (cost.Yuanbao > 0) parts.Add(session.Display.Ui("craft.premium", cost.Yuanbao));
        if (cost.Quantity > 0) parts.Add($"{session.Display.Name(material!)} ×{cost.Quantity}");
        return parts.Count == 0 ? session.Display.Ui("craft.free") : string.Join("、", parts);
    }

    private string Quote(ForgeOffer offer)
    {
        var text = $"{offer.Label}（{offer.Chance * 100:G}%）：{Cost(offer.Success)}";
        if (offer.Chance < 1) text += session.Display.Ui("craft.failed_cost", Cost(offer.Failure ?? new()));
        if (offer.MaxDraws > 0)
            text += session.Display.Ui("craft.keep_cost", offer.MaxDraws, Cost(offer.Keep ?? offer.Success));
        if (offer.Success.Yuanbao > 0) text += session.Display.Ui("craft.auto_save");
        return text;
    }

    private async ValueTask<int> Choose(string title, IEnumerable<string> options, string cancel)
    {
        var views = options.Select((text, i) => new ChoiceOptionView(i, text)).ToList();
        int last = views.Count;
        views.Add(new(last, cancel));
        return await request.WaitAsync(host.ChooseOptionAsync(
            new ChoiceContext("", title, views) { CancelIndex = last }, request.Token));
    }

    public async ValueTask<Decision> Select(ForgeOffer[] offers, string title,
        IReadOnlyList<AffixDefinition> original, Func<IReadOnlyList<AffixDefinition>?> create,
        IReadOnlyDictionary<StatType,int>? targets, Action<StatType,int> selectTarget)
    {
        var profile = session.Profile;
        var bag = request.State.Inventory;
        var money = request.State.Currency;
        var goldRevision = profile.YuanbaoRevision;
        var silverRevision = money.Revision;
        var stock = material != null && bag.ContainsStack(material) ? bag.GetStack(material) : null;
        var revision = stock?.Revision;
        bool Valid() => current() && profile == session.Profile && profile.YuanbaoRevision == goldRevision &&
            money.Revision == silverRevision && (material == null || (stock == null ? !bag.ContainsStack(material) :
                bag.ContainsEntry(stock) && stock.Revision == revision));
        bool Enough(ForgeFee fee) => money.CanSpendSilver(fee.Silver) &&
            profile.CanSpendYuanbao(fee.Yuanbao) && (fee.Quantity == 0 || bag.ContainsStack(material!, fee.Quantity));

        if (targets != null)
        {
            var rows = targets.ToArray();
            if (rows.Length == 0) return Reject("no_pool");
            string Show(KeyValuePair<StatType,int> p) =>
                describe([new StatModifierAffix(p.Key, ModifierValue.Add(p.Value))]);
            int which = await Choose(title, rows.Select(Show), session.Display.Ui("choice.cancel"));
            if (!Valid()) return Reject("stale");
            if ((uint)which >= rows.Length) return Reject("cancelled");
            selectTarget(rows[which].Key, rows[which].Value);
            title += $"：{Show(rows[which])}";
        }

        var chosen = await Choose(title, offers.Select(Quote), session.Display.Ui("choice.cancel"));
        if (!Valid()) return Reject("stale");
        if ((uint)chosen >= offers.Length) return Reject("cancelled");
        var offer = offers[chosen];
        if (!Enough(offer.Success)) return Reject("insufficient");
        if (offer.Success.Yuanbao > 0 && !session.Capabilities.Supports(Mods.ModCapabilities.Payments))
            return Reject("unsupported");
        var discarded = offer.Keep ?? offer.Success;
        var failed = offer.Failure ?? new();
        var drafts = new List<(int Number, IReadOnlyList<AffixDefinition> Values)>();
        var total = new ForgeFee();
        for (int n = 1; n <= Math.Max(1, offer.MaxDraws); n++)
        {
            bool success = offer.Chance == 1 || offer.Chance > 0 && session.RandomService.NextDouble() < offer.Chance;
            var draft = success ? create() : null;
            if (!Valid()) return Reject("stale");
            if (success && draft == null) return Reject("conflict");
            if (success)
            {
                if (offer.MaxDraws == 0)
                    return new("changed", offer.Success, n, draft, offer.Label);
                drafts.Add((n, draft!));
                total += discarded;
            }
            else
            {
                total += failed;
                if (drafts.Count == 0) return new(total.Charged ? "failed_paid" : "failed", total, n, null, offer.Label);
            }

            // The next quote reserves the full success price. Keeping any earlier
            // candidate costs the same as adopting the last one.
            var adopt = new ForgeFee(total.Silver - discarded.Silver, total.Yuanbao - discarded.Yuanbao,
                total.Quantity - discarded.Quantity) + offer.Success;
            var options = drafts.Select(d => session.Display.Ui("craft.adopt", d.Number, describe(d.Values), Cost(adopt))).ToList();
            bool again = n < offer.MaxDraws && Enough(total + offer.Success) && Enough(adopt + failed);
            if (again) options.Add(session.Display.Ui("craft.reroll", Quote(offer)));
            int index = await Choose(session.Display.Ui("craft.round", describe(original), n,
                success ? session.Display.Ui("craft.success") : session.Display.Ui("craft.failure")),
                options, session.Display.Ui("craft.keep", Cost(total)));
            if (!Valid()) return Reject("stale");
            if ((uint)index < drafts.Count)
                return new("changed", adopt, n, drafts[index].Values, offer.Label);
            if (!again || index != drafts.Count)
                return new(total.Charged ? "kept_paid" : "kept", total, n, null, offer.Label);
        }
        throw new InvalidOperationException("改造轮数越界。");
    }
}
