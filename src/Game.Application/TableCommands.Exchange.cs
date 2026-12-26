using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Persistence;
using Game.Core.Story;

namespace Game.Application;

internal sealed partial class TableCommands
{
    [StoryCommand("table_exchange")]
    public void Exchange(string tableId, int level, string actorId, int requested, string result, string once = "")
    {
        var quote = Plan(session, tableId, level, actorId, requested, once);
        Deliver(quote, result);
    }

    internal async ValueTask ConfirmExchange(string tableId, int level, string actorId, int requested,
        string result, string once, int timeoutMs, string prompt, string confirm, string cancel,
        CancellationToken cancellationToken)
    {
        if (!session.Capabilities.Enabled.Contains(Mods.ModCapabilities.StoryFlow))
            throw new InvalidOperationException("flow_exchange 需要 story.flow。");
        ArgumentOutOfRangeException.ThrowIfNegative(timeoutMs);
        var quote = Plan(session, tableId, level, actorId, requested, once);
        if (!quote.Payable)
        {
            Deliver(quote, result);
            return;
        }
        variables.ValidateReceipt(Fields(result, quote));
        using var request = session.Execution.BeginRequest("flow_exchange", cancellationToken);
        request.Ticket.Target = actorId.Length == 0 ? tableId : actorId;
        request.Ticket.Revision = quote.MaterialRevision;
        var choice = TransactionPrompt.Create(session.Display, quote.Describe(session.Display),
            session.Display.Ui("choice.confirm"), prompt, confirm, cancel);
        long displayed = session.DisplayRevision;
        var answer = await request.ChooseAsync(session, host, choice, timeoutMs);
        if (!request.CanReport) return;
        var current = answer switch
        {
            null => quote.Reject(request.Ticket.Result!),
            1 => quote.Reject("cancelled"),
            0 when displayed != session.DisplayRevision => quote.Reject("stale"),
            0 => Plan(session, tableId, level, actorId, requested, once),
            _ => throw new InvalidOperationException("确认窗口返回了无效选项。"),
        };
        if (answer == 0 && current != quote) current = quote.Reject("stale");
        if (answer == null || request.Complete(current.Status)) Deliver(current, result, confirmed: true);
    }

    internal sealed record Quote(string Status, ExchangeRecord Row, ItemDefinition? Material = null,
        ItemDefinition? Product = null, CharacterInstance? Actor = null, Inventory? Bag = null,
        StackInventoryEntry? MaterialStack = null, long MaterialRevision = 0,
        StackInventoryEntry? ProductStack = null, long ProductRevision = 0)
    {
        public bool Payable => Status is "applied" or "partial";
        public Quote Reject(string reason) => new(reason, Row with { Count = 0, Silver = 0, Cost = 0, Yield = 0, Hp = 0, Mp = 0 });
        public string Describe(DataText display)
        {
            var parts = new List<string> { display.Ui("choice.quantity", Row.Count, Row.Requested) };
            if (Actor != null) parts.Add($"{display.Name(Actor)}（{Actor.Id}）");
            if (Row.Silver > 0) parts.Add(display.Ui("choice.pay", Row.Silver));
            if (Row.Cost > 0) parts.Add(display.Ui("choice.consume", display.Name(Material!), Row.Cost));
            if (Row.Yield > 0) parts.Add(display.Ui("choice.item", display.Name(Product!), Row.Yield));
            if (Row.Hp > 0) parts.Add(display.Ui("choice.hp", Row.Hp));
            if (Row.Mp > 0) parts.Add(display.Ui("choice.mp", Row.Mp));
            return string.Join("，", parts) + "。";
        }
    }

    internal static Dictionary<string, ExpressionValue> Fields(string result, Quote quote) => new()
    {
        [result] = ExpressionValue.FromString(quote.Status),
        [result + "_count"] = ExpressionValue.FromNumber(quote.Row.Count),
        [result + "_silver"] = ExpressionValue.FromNumber(quote.Row.Silver),
        [result + "_cost"] = ExpressionValue.FromNumber(quote.Row.Cost),
        [result + "_yield"] = ExpressionValue.FromNumber(quote.Row.Yield),
        [result + "_hp"] = ExpressionValue.FromNumber(quote.Row.Hp),
        [result + "_mp"] = ExpressionValue.FromNumber(quote.Row.Mp),
    };

    internal static Quote Plan(GameSession session, string tableId, int level, string actorId, int requested, string once)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(requested);
        if (once.Trim() != once) throw new ArgumentException("无效的结算键。");
        var state = session.State;
        var table = session.ContentRepository.Tables.Get(tableId);
        var recipe = table.Recipe ?? throw new InvalidOperationException($"{tableId} 未声明配方。");
        var empty = new ExchangeRecord(once, tableId, level, actorId, requested, 0, 0, 0, 0, 0, 0);
        if (once.Length > 0 && state.Story.ResourceChange(once) != null) return new("conflict", empty);
        if (once.Length > 0 && state.Story.Exchange(once) is { } prior)
            return prior.Table != tableId || prior.Level != level || prior.Actor != actorId || prior.Requested != requested
                ? new("conflict", empty) : new("replayed", prior);

        int Amount(string name, int fallback = 0) => table.Fields.ContainsKey(name)
            ? table.Read(name, level)!.Value.AsInt32(name) : fallback;
        int cost = recipe.Material == "" ? 0 : Amount("cost", 1);
        int yield = recipe.Product == "" ? 0 : Amount("yield", 1);
        // Only stacks participating in this level's transaction can invalidate its quote.
        var ingredient = cost == 0 ? null : session.ContentRepository.GetItem(recipe.Material);
        var product = yield == 0 ? null : session.ContentRepository.GetItem(recipe.Product);
        int hp = Amount("hp"), mp = Amount("mp"), fee = Amount("silver");
        var inventory = state.Inventory;
        state.Party.TryGetMember(actorId, out var actor);
        if ((hp > 0 || mp > 0 || actorId.Length != 0) && actor == null) return new("stale", empty);
        if (recipe.Mode == "clip" && requested != 1) return new("single", empty);
        int cap = session.CharacterResourceLimitPolicy.GetMaxHpMp();
        int Room(StatType stat) => Math.Max(0, cap - (actor?.GetBaseStat(stat) ?? 0));
        if (recipe.Mode == "clip")
        {
            hp = Math.Min(hp, Room(StatType.MaxHp));
            mp = Math.Min(mp, Room(StatType.MaxMp));
        }
        if (hp == 0 && mp == 0 && yield == 0) return new("limit", empty);

        int count = requested;
        string blocked = "limit";
        void Limit(int capacity, int perUnit, string reason)
        {
            if (perUnit <= 0 || capacity / perUnit >= count) return;
            count = capacity / perUnit;
            blocked = reason;
        }
        StackInventoryEntry? Stack(ItemDefinition? item) =>
            item != null && inventory.ContainsStack(item) ? inventory.GetStack(item) : null;
        var materialStack = Stack(ingredient);
        var productStack = Stack(product);
        Limit(state.Currency.Silver, fee, "funds");
        Limit(materialStack?.Quantity ?? 0, cost, "material");
        if (product != null)
            Limit(inventory.CanAddItem(product, 1) ? int.MaxValue - (productStack?.Quantity ?? 0) : 0, yield, "full");
        Limit(Room(StatType.MaxHp), hp, "limit");
        Limit(Room(StatType.MaxMp), mp, "limit");
        if (count == 0 || count < requested && recipe.Mode == "batch") return new(blocked, empty);
        var row = empty with { Count = count, Silver = fee * count, Cost = cost * count, Yield = yield * count,
            Hp = hp * count, Mp = mp * count };
        return new(count == requested ? "applied" : "partial", row, ingredient, product, actor, inventory,
            materialStack, materialStack?.Revision ?? 0, productStack, productStack?.Revision ?? 0);
    }

    private void Deliver(Quote quote, string result, bool confirmed = false)
    {
        var receipt = Fields(result, quote);
        if (!quote.Payable)
        {
            variables.PublishReceipt(receipt);
            return;
        }
        variables.ValidateReceipt(receipt);
        var state = session.State;
        var actual = Apply(session, quote);
        variables.PublishReceipt(receipt);
        if (session.State == state && actual != null)
            session.History.Add(new(session.Display.Ui("choice.exchange"), session.Display.Ui(confirmed ? "choice.confirm" : "choice.done"),
                confirmed ? quote.Describe(session.Display) : null, actual));
        Notify(session, state, quote.Row);
    }

    internal static string? Apply(GameSession session, Quote quote, PublicPreview? display = null)
    {
        var row = quote.Row;
        var state = session.State;
        bool showGain = session.History.Enabled && (display == null || display.Outcome != null);
        int hp = showGain && row.Hp > 0 ? quote.Actor!.GetBaseStat(StatType.MaxHp) : 0;
        int mp = showGain && row.Mp > 0 ? quote.Actor!.GetBaseStat(StatType.MaxMp) : 0;
        if (row.Cost > 0) state.Inventory.RemoveItem(quote.Material!, row.Cost);
        if (row.Silver > 0) state.Currency.SpendSilver(row.Silver);
        if (row.Yield > 0) state.Inventory.AddItem(quote.Product!, row.Yield);
        if (row.Hp > 0) quote.Actor!.AddBaseStat(StatType.MaxHp, row.Hp);
        if (row.Mp > 0) quote.Actor!.AddBaseStat(StatType.MaxMp, row.Mp);
        if (row.Key.Length > 0) state.Story.RecordExchange(row);
        if (!session.History.Enabled) return null;
        var lines = new List<string>();
        if (display == null || display.Cost != null)
        {
            if (row.Silver > 0) lines.Add(session.Display.Ui("choice.pay", row.Silver));
            if (row.Cost > 0) lines.Add(session.Display.Ui("choice.consume", session.Display.Name(quote.Material!), row.Cost));
        }
        if (showGain)
        {
            if (row.Yield > 0) lines.Add(session.Display.Ui("choice.item", session.Display.Name(quote.Product!), row.Yield));
            if (quote.Actor is { } actor)
            {
                if (row.Hp > 0) lines.Add(ReadingHistory.Difference(session.Display, $"{session.Display.Name(actor)} · {session.Display.Stat(StatType.MaxHp)}", hp, actor.GetBaseStat(StatType.MaxHp)));
                if (row.Mp > 0) lines.Add(ReadingHistory.Difference(session.Display, $"{session.Display.Name(actor)} · {session.Display.Stat(StatType.MaxMp)}", mp, actor.GetBaseStat(StatType.MaxMp)));
            }
        }
        return lines.Count == 0 ? null : string.Join("，", lines);
    }

    internal static void Notify(GameSession session, GameState state, ExchangeRecord row)
    {
        if (state == session.State && row.Silver > 0) session.Events.Publish(new CurrencyChangedEvent());
        if (state == session.State && (row.Cost > 0 || row.Yield > 0)) session.Events.Publish(new InventoryChangedEvent());
        if (state == session.State && (row.Hp > 0 || row.Mp > 0)) session.Events.Publish(new CharacterChangedEvent(row.Actor));
    }
}
