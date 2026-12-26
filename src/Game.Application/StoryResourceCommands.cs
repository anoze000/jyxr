using Game.Core.Story;

namespace Game.Application;

internal sealed class StoryResourceCommands(GameSession session, StoryVariableMutationService variables)
{
    [StoryCommand("flow_change")]
    public void Change(string kind, string target, int delta, string result, bool allowPartial = false,
        string once = "")
    {
        if (kind is not ("silver" or "item") || kind == "silver" && target.Length != 0)
            throw new ArgumentException("flow_change 仅支持 silver（空键）与 item（物品键）。");
        if (once.Trim() != once) throw new ArgumentException("无效的收支键。");
        var state = session.State;
        var bag = state.Inventory;
        var item = kind == "item" ? session.ContentRepository.GetItem(target) : null;
        int before = item == null ? state.Currency.Silver :
            bag.ContainsStack(item) ? bag.GetStack(item).Quantity : 0;
        int actual = delta;
        var status = delta == 0 ? "unchanged" : "applied";
        if (once.Length > 0 && state.Story.ResourceChange(once) is { } prior)
        {
            actual = 0;
            status = prior.Kind == kind && prior.Target == target && prior.Requested == delta &&
                prior.AllowPartial == allowPartial ? "replayed" : "conflict";
        }
        else if (once.Length > 0 && state.Story.Exchange(once) != null)
        {
            actual = 0;
            status = "conflict";
        }
        else if ((long)before + delta < 0)
        {
            actual = allowPartial ? -before : 0;
            status = actual != 0 ? "partial" : item == null ? "funds" : "material";
        }
        else if (delta > 0 && (item != null ? !bag.CanAddItem(item, delta) : delta > int.MaxValue - before))
        {
            actual = 0;
            status = "full";
        }

        var fields = new Dictionary<string, ExpressionValue>
        {
            [result] = ExpressionValue.FromString(status),
            [result + "_requested"] = ExpressionValue.FromNumber(delta),
            [result + "_actual"] = ExpressionValue.FromNumber(actual),
            [result + "_before"] = ExpressionValue.FromNumber(before),
            [result + "_after"] = ExpressionValue.FromNumber(before + actual),
        };
        variables.ValidateReceipt(fields);
        if (actual != 0)
        {
            if (item == null) state.Currency.ChangeSilver(actual);
            else if (actual > 0) bag.AddItem(item, actual);
            else bag.RemoveItem(item, -actual);
            if (once.Length > 0)
                state.Story.RecordResourceChange(new(once, kind, target, delta, allowPartial, before, actual));
        }
        variables.PublishReceipt(fields);
        if (state != session.State || actual == 0) return;
        if (item == null) session.Events.Publish(new CurrencyChangedEvent());
        else session.Events.Publish(new InventoryChangedEvent());
    }
}
