using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

internal sealed partial class TableCommands(GameSession session, IRuntimeHost host, StoryVariableMutationService variables)
{
    private sealed record Candidate(string Key, string Label, object Source, long Revision, int Quantity);

    private IEnumerable<Candidate> Rows(GameState state, RuleTable table, int level, string source, string group)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var links = table.At(level, group);
        if (source == "links")
        {
            foreach (var link in links)
                yield return new(link.Id, link.Label, link, 0, 1);
            yield break;
        }
        if (source == "bag")
        {
            var items = state.Inventory.Entries.ToLookup(e => e.Definition.Id);
            foreach (var link in links.Where(l => l.Kind == "item"))
            foreach (var entry in items[link.Target])
            {
                var key = entry is EquipmentInstanceInventoryEntry piece
                    ? "equipment:" + piece.Equipment.Id : $"stack:{entry.EntryNumber}";
                int count = entry is StackInventoryEntry stack ? stack.Quantity : 1;
                if (seen.Add(key)) yield return new(key, $"{link.Label}（{key}）×{count}", entry, entry.Revision, count);
            }
            yield break;
        }

        var roster = RuleContextCommands.Select(state.Party, source).ToLookup(c => c.Definition.Id);
        foreach (var link in links.Where(l => l.Kind == "character"))
        foreach (var actor in roster[link.Target])
            if (seen.Add(actor.Id))
                yield return new(actor.Id, $"{link.Label} · {session.Display.Name(actor)}（{actor.Id}）", actor, 0, 1);
    }

    [StoryCommand("table_pick")]
    public async ValueTask Pick(string tableId, int level, string source, string result, int min = 1, int max = 1,
        string group = "", int quantity = 1, CancellationToken cancellationToken = default)
    {
        if (min < 1 || max < min || quantity < 1 || (quantity != 1 && source != "bag"))
            throw new ArgumentException("选择数量、上下限或来源不符。");
        var table = session.ContentRepository.Tables.Get(tableId);
        using var request = session.Execution.BeginRequest("table_pick", cancellationToken);
        var state = request.State;
        var entries = Rows(state, table, level, source, group).ToArray();
        var remaining = entries.Where(row => row.Quantity >= quantity).ToList();
        var chosen = new List<Candidate>();
        Dictionary<string, ExpressionValue> Receipt(string status) => new()
        {
            [result] = ExpressionValue.FromString(status),
            [result + "_keys"] = ExpressionValue.FromList(status == "selected" ?
                chosen.Select(c => ExpressionValue.FromString(c.Key)).ToArray() : []),
            [result + "_count"] = ExpressionValue.FromNumber(status == "selected" ? chosen.Count : 0),
            [result + "_quantity"] = ExpressionValue.FromNumber(status == "selected" ? quantity : 0),
        };
        void Finish(string status)
        {
            if (request.Complete(status)) variables.PublishReceipt(Receipt(status));
        }
        variables.ValidateReceipt(Receipt("empty"));
        if (remaining.Count < min)
        {
            Finish(entries.Length == 0 ? "empty" : "insufficient");
            return;
        }

        var unavailable = entries.Where(r => r.Quantity < quantity).Select(r => session.Display.Ui("select.short", r.Label));
        var hint = string.Join("；", unavailable);
        while (chosen.Count < max && remaining.Count != 0)
        {
            var views = remaining.Select((c, i) => new ChoiceOptionView(i, c.Label)).ToList();
            int accept = chosen.Count >= min ? views.Count : -1;
            if (accept >= 0) views.Add(new(accept, session.Display.Ui("select.done")));
            int cancel = views.Count;
            views.Add(new(cancel, session.Display.Ui("choice.cancel")));
            var title = session.Display.Ui("select.title", min, max, chosen.Count) + (hint.Length == 0 ? "" : "\n" + hint);
            var index = await request.WaitAsync(host.ChooseOptionAsync(new ChoiceContext("", title, views), request.Token));
            if (!request.IsCurrent) return;
            if (index == cancel) { Finish("cancelled"); return; }
            if ((uint)index >= (uint)views.Count) throw new InvalidOperationException("菜单返回了无效行。");
            if (index == accept) break;
            chosen.Add(remaining[index]);
            remaining.RemoveAt(index);
        }

        var live = Rows(state, table, level, source, group).ToDictionary(c => c.Key, StringComparer.Ordinal);
        foreach (var row in chosen)
        {
            request.Ticket.Target = row.Key;
            request.Ticket.Revision = row.Revision;
            if (!live.TryGetValue(row.Key, out var current) || !ReferenceEquals(row.Source, current.Source) ||
                row.Revision != current.Revision || row.Quantity != current.Quantity)
            {
                Finish("stale");
                return;
            }
        }
        Finish("selected");
    }
}
