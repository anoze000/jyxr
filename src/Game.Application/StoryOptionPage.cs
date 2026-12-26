using Game.Core.Definitions;
using Game.Core.Story;

namespace Game.Application;

// Host supplies the public localized rendering for the current revision, never a callback.
public interface IStoryReadingCapture
{
    void Presented(int index, long revision, string label, string? preview);
}

// A page borrows the outer choice ticket. It never invokes a second command or replays DSL guards.
internal sealed class StoryOptionPage : IStoryOptionPage, IStoryCheckDetail, IStoryReadingCapture
{
    private readonly GameSession _session;
    private readonly StoryExecutionContext _context;
    private readonly StoryRequestTicket _ticket;
    private readonly long _displayRevision;
    private readonly ReadingConditionFrame _owner;
    private readonly List<(ChoiceOptionView Source, string? Key, bool Cancel, ReadingButton? Button, StoryPreview? Preview)> _items = [];

    private sealed record Snapshot(StoryPreviewAction? Action, PublicPreview Display, bool Enabled,
        string Label, IReadOnlyList<ReadingRun>? Runs, long Revision);
    private Dictionary<int, Snapshot> _shown = [];
    private readonly Dictionary<int, (long Revision, string Label, string? Quote)> _presented = [];

    public void Presented(int index, long revision, string label, string? preview)
    {
        if (IsCurrent && _session.History.Enabled)
            _presented[index] = (revision, label, preview);
    }

    private long _revision;
    private bool _closed;
    public CheckDisclosure Detail
    {
        get => _session.Settings.CheckDetail;
        set
        {
            if (IsCurrent && Enum.IsDefined(value)) _session.Settings.CheckDetail = value;
        }
    }

    private StoryOptionPage(GameSession session, StoryExecutionContext context, StoryRequestTicket ticket)
    {
        _session = session;
        _displayRevision = session.DisplayRevision;
        _context = context;
        _ticket = ticket;
        _owner = Capture();
    }

    public bool IsCurrent => !_closed && _displayRevision == _session.DisplayRevision && _owner.IsCurrent && _ticket.Result == null && ReferenceEquals(_session.Execution.Pending, _ticket);
    private ReadingConditionFrame Capture() => _session.Conditions.Capture(ReadingContext.Game, _context.Variables);

    internal static ChoiceContext Bind(GameSession session, StoryExecutionContext context, StoryRequestTicket ticket,
        string? script, ChoiceContext choice, ChoiceContext? authored = null, string? result = null, string[]? keys = null)
    {
        var catalog = session.ContentRepository.StoryOptions;
        if (!catalog.Enabled(script)) return choice;

        var page = new StoryOptionPage(session, context, ticket);
        var package = script!.Split('/')[0];
        for (int i = 0; i < choice.Options.Count; ++i)
        {
            var option = choice.Options[i];
            bool cancel = option.Index == choice.CancelIndex;
            var key = cancel ? null : keys?[i];
            var reference = authored != null ? StoryOptionCatalog.Reference(authored.Options[i].Text)
                : key != null ? catalog.MenuButton(script!, result!, key) : null;
            page._items.Add((option, key, cancel,
                reference == null ? null : session.ContentRepository.ReadingButtons.Entries[reference],
                reference == null ? null : session.ContentRepository.StoryPreviews.Find(package, reference)));
        }
        var rows = page.Render(page._owner);
        return choice with
        {
            Page = page,
            Options = rows.Where(r => r.Enabled).Select(r => new ChoiceOptionView(r.Index, r.Text)).ToArray()
        };
    }

    public IReadOnlyList<StoryOptionRow> Refresh() => IsCurrent
        ? Render(Capture()) : throw new OperationCanceledException("剧情选项已失效。");

    private IReadOnlyList<StoryOptionRow> Render(ReadingConditionFrame frame)
    {
        var snapshots = new Dictionary<int, Snapshot>();
        var rows = new List<StoryOptionRow>(_items.Count);
        foreach (var (source, key, cancel, button, preview) in _items)
        {
            if (button == null)
            {
                rows.Add(new(source.Index, key, source.Text, true, cancel));
                continue;
            }
            if (!button.Visible.Select(frame.Evaluate)) continue;
            var enabled = button.Enabled.Select(frame.Evaluate);
            var label = frame.BindText(button.Label.Select(frame.Evaluate));
            var hint = button.Hint.Select(frame.Evaluate);
            var row = new StoryOptionRow(source.Index, key, label.Render(ReadingLayout.Label, _session.Display.Locale).PlainText, enabled, false,
                label, hint, hint == null ? null : frame.BindText(hint.Text));
            if (preview != null)
            {
                var action = preview.Action == null ? null : StoryPreviewAction.Plan(_session, frame, preview.Action);
                var display = PublicPreview.Project(preview.Show, frame, action, Detail, _session.Display);
                if (display.Time != null && action is { Blocked: null } &&
                    preview.Show?.Reminders?.Select(frame.Evaluate) == true)
                    display = display with { Forecast = _session.Reminders.ForAction(action.Slots, preview.Show.Delivery, _session.Display.Locale) };
                var text = display.Bind(frame, action?.Chance != null, _session.Display);
                var runs = text?.Render(ReadingLayout.Hint, _session.Display.Locale).Runs;
                enabled &= action?.Blocked == null;
                if (!_shown.TryGetValue(source.Index, out var old) || old.Action != action ||
                    old.Display != display || old.Enabled != enabled || old.Label != row.Text ||
                    !(old.Runs ?? []).SequenceEqual(runs ?? []))
                    old = new(action, display, enabled, row.Text, runs, ++_revision);
                snapshots.Add(source.Index, old);
                row = row with { Enabled = enabled, Revision = old.Revision,
                    AdjustableCheck = display.CanAdjust };
                if (text != null && preview.Show is { } show)
                {
                    if (show.Placement != PreviewPlacement.Hover) row = row with { Summary = text };
                    if (show.Placement != PreviewPlacement.Inline)
                        row = row with { Help = text, Hint = new(button.Key, ButtonHintTrigger.Both, show.DelayMs, show.Panel) };
                }
            }
            rows.Add(row);
        }
        if (!rows.Any(r => r.Enabled))
            throw new InvalidOperationException($"{_ticket.ScriptId}「{_ticket.Segment}」{_ticket.Owner}：必选项全部隐藏或锁定，请提供可用的退出分支。");
        _shown = snapshots;
        return rows;
    }

    // False means an answer arrived against an old quote. Reopen the original choice without replaying its DSL.
    internal static bool TrySubmit(GameSession session, ChoiceContext choice, int index, StoryVariableMutationService variables,
        IRuntimeHost host, Dictionary<string, ExpressionValue>? menu = null)
    {
        long generation = session.Generation;
        string? label = null, quote = null, actual = null, message = null;
        if (choice.Page is StoryOptionPage page)
        {
            if (!page.IsCurrent) return false;
            var offered = page._shown.GetValueOrDefault(index);
            var row = page.Refresh().FirstOrDefault(r => r.Index == index);
            if (offered is { Enabled: true } && offered.Revision != row?.Revision)
            {
                page._closed = true;
                return false;
            }
            if (row is not { Enabled: true } || offered is { Enabled: false } || offered == null && row.Revision != 0)
                throw new InvalidOperationException($"无法提交隐藏、锁定或不存在的选项 {index}。");
            page._closed = true;
            if (session.History.Enabled && !row.Cancel)
            {
                bool localized = page._presented.TryGetValue(index, out var shown) && shown.Revision == row.Revision;
                label = localized ? shown.Label : row.Text;
                if (offered?.Runs is { Count: > 0 } runs)
                    quote = localized ? shown.Quote : string.Concat(runs.Select(r => r.Text));
            }
            if (offered?.Action != null)
            {
                message = offered.Action.Commit(session, variables, menu ?? [], offered.Display, out actual);
                menu = null; // committed atomically with the action
            }
        }
        else if (session.History.Enabled && choice.CancelIndex != index)
            label = choice.Options.FirstOrDefault(o => o.Index == index)?.Text;
        if (menu != null) variables.PublishReceipt(menu);
        if (session.Generation == generation && !session.IsRetired)
        {
            if (label != null) session.History.Add(new(session.Display.Ui("choice.selected"), label, quote, actual));
            if (message != null && host is IStoryOptionFeedback feedback) feedback.ShowReceipt(message);
        }
        return true;
    }
}
