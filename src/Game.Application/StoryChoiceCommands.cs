using Game.Core.Definitions;
using Game.Core.Story;

namespace Game.Application;

internal static class TransactionPrompt
{
    // Wording cannot remove the quote, change a price, or remap either answer.
    public static ChoiceContext Create(DataText display, string quote, string accept, string prompt, string confirm, string cancel) =>
        new("", string.IsNullOrWhiteSpace(prompt) ? quote : quote + "\n" + prompt,
            [new(0, string.IsNullOrWhiteSpace(confirm) ? accept : confirm),
             new(1, string.IsNullOrWhiteSpace(cancel) ? display.Ui("choice.cancel") : cancel)]) { CancelIndex = 1 };
}

internal sealed class StoryChoiceCommands(GameSession session, IRuntimeHost host, StoryVariableMutationService variables, StoryExecutionContext context)
{
    // Only compiled literal references are rebound. Dynamic values remain data.
    internal Func<int, string, string>? MenuText { get; set; }

    [StoryCommand("flow_document")]
    public async ValueTask Document(string key, string result, CancellationToken cancellationToken = default)
    {
        variables.ValidateTextResult(result);
        if (host is not IReadingDocumentHost reader)
            throw new InvalidOperationException("当前宿主不能打开长文。");
        var generation = session.Generation;
        var exit = await ReadingDocumentPage.OpenAsync(session, key, Core.Definitions.ReadingContext.Game,
            reader, context.Variables, cancellationToken);
        if (generation == session.Generation && exit != null) variables.Assign(result, ExpressionValue.FromString(exit));
    }

    [StoryCommand("flow_exchange")]
    public ValueTask Exchange(string tableId, int level, string actorId, int requested, string result,
        string once = "", int timeoutMs = 0, string prompt = "", string confirm = "", string cancel = "",
        CancellationToken cancellationToken = default)
    {
        if (!session.Capabilities.Enabled.Contains(Mods.ModCapabilities.RuleTables))
            throw new InvalidOperationException("flow_exchange 需要 data.tables。");
        return new TableCommands(session, host, variables).ConfirmExchange(
            tableId, level, actorId, requested, result, once, timeoutMs, prompt, confirm, cancel, cancellationToken);
    }

    [StoryCommand("flow_choose")]
    public async ValueTask Choose(string result, string prompt, IReadOnlyList<string> keys,
        IReadOnlyList<string> labels, int timeoutMs = 0, IReadOnlyList<string>? order = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(timeoutMs);
        var ids = keys.ToArray();
        if (ids.Length != labels.Count || ids.Any(string.IsNullOrWhiteSpace) ||
            ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
            throw new ArgumentException("选择键须非空、唯一并与显示文字逐项对应。");
        var originals = labels.ToArray();
        int[]? source = null;
        if (order != null)
        {
            if (order.Count != ids.Length) throw new ArgumentException("排序列与选择键必须等长。");
            var before = ids;
            source = Enumerable.Range(0, ids.Length).OrderBy(i => order[i], StringComparer.Ordinal).ToArray();
            ids = source.Select(i => before[i]).ToArray();
        }
        var render = MenuText;
        long initial = session.DisplayRevision;
        Dictionary<string, ExpressionValue> Fields(string status, string key) => new()
        {
            [result] = ExpressionValue.FromString(status),
            [result + "_key"] = ExpressionValue.FromString(key),
        };
        variables.ValidateReceipt(Fields("empty", ""));
        if (ids.Length == 0)
        {
            variables.PublishReceipt(Fields("empty", ""));
            return;
        }
        using var request = session.Execution.BeginRequest("flow_choose", cancellationToken);
        var started = timeoutMs == 0 ? 0 : session.StoryClock.GetTimestamp();
        var remaining = timeoutMs;
        while (true)
        {
            long revision = session.DisplayRevision;
            string Label(int i, string text) => revision == initial ? text : render?.Invoke(i, text) ?? text;
            var options = Enumerable.Range(0, ids.Length).Select(i =>
            {
                int j = source?[i] ?? i;
                return new ChoiceOptionView(i, Label(j, originals[j]));
            }).ToList();
            options.Add(new(ids.Length, session.Display.Ui("choice.cancel")));
            var choice = new ChoiceContext("", Label(-1, prompt), options) { CancelIndex = ids.Length };
            var offered = StoryOptionPage.Bind(session, context, request.Ticket, request.Ticket.ScriptId,
                choice, result: result, keys: ids);
            var selected = await request.PresentAsync(session, host, offered, remaining);
            if (!request.CanReport) return;
            if (request.Ticket.Result != null) break;
            if (revision == session.DisplayRevision && selected is int index)
            {
                if ((uint)index > (uint)ids.Length) throw new InvalidOperationException("菜单返回了无效选项。");
                var key = index == ids.Length ? "" : ids[index];
                var status = key.Length == 0 ? "cancelled" : "selected";
                if (StoryOptionPage.TrySubmit(session, offered, index, variables, host, Fields(status, key)))
                {
                    if (key.Length != 0) request.Ticket.Target = key;
                    request.Complete(status);
                    return;
                }
            }
            if (timeoutMs == 0) continue;
            var left = timeoutMs - session.StoryClock.GetElapsedTime(started).TotalMilliseconds;
            if (left <= 0) { request.Stop("timeout"); break; }
            remaining = (int)Math.Ceiling(left);
        }
        variables.PublishReceipt(Fields(request.Ticket.Result!, ""));
    }
}
