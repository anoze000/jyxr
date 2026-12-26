using Game.Application.Formatters;
using Game.Core.Definitions;
using Game.Core.Model;
using static Game.Application.StoryTimeKeyExpirationService;

namespace Game.Application;

// Immutable public facts; a later visit to the same stage is a different offer.
public sealed record TaskForecast(InfoIdentity Identity, string Text, bool Late);

public sealed class TaskReminderService(GameSession session)
{
    private sealed record Candidate(TaskReminder Rule, InfoIdentity Identity, string Title,
        StoryTimeKeyState? Timer, long Due, int Urgency, int Priority, string Summary, string Description);

    public bool Enabled => !session.IsRetired && session.Capabilities.Enabled.Contains(Mods.ModCapabilities.TaskReminders)
        && session.ContentRepository.TaskReminders.Entries.Count != 0;

    private DataText Display(string locale) => locale.Length == 0
        ? session.Display : session.ContentRepository.DataTexts.For(locale);

    public IReadOnlyList<InfoRow> Journal(string locale = "") => Read(locale)
        .Select(r => new InfoRow(r.Identity, r.Summary, r.Description)
            { InspectionPackage = r.Rule.InspectionPackage, InspectionTitle = r.Rule.InspectionPackage == null ? null : r.Title }).ToArray();

    public string? Headline(string locale = "") => Read(locale).FirstOrDefault()?.Summary;

    internal string? Passage(string key, string locale) =>
        Read(locale, key).FirstOrDefault()?.Description;

    public TaskForecast? ForAction(int slots, string? delivery = null, string locale = "")
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slots);
        return Forecast(slots, 0, null, delivery, locale);
    }

    public TaskForecast? ForLocation(MapObjectState location, string locale = "")
    {
        if (!Enabled || !location.IsAvailable(session.State)) return null;
        var total = session.MapService.PreviewInteractionConsumedTimeSlots(location);
        return total <= 0 ? null : Forecast(total - 1, 1, location, null, locale);
    }

    private TaskForecast? Forecast(int travel, int interaction, MapObjectState? location, string? delivery, string locale)
    {
        long now = GetTotalTimeSlots(session.State.Clock);
        long arrival = now + travel;
        var display = Display(locale);
        TaskForecast? first = null, direct = null;
        foreach (var row in Read(locale))
        {
            if (row.Timer is not { } timer) continue;
            bool destination = location == null ? delivery == row.Rule.Key :
                row.Rule.Map == location.MapId && row.Rule.Location == location.Location.Id;
            long finish = arrival + interaction + (destination ? row.Rule.DeliverySlots : 0);
            bool lateAtArrival = IsDue(arrival, timer), late = IsDue(finish, timer);
            bool travelShown = destination || location != null;
            string outcome = lateAtArrival ? (travelShown ? "task.arrive_late" : "task.action_late") :
                late ? (destination ? "task.delivery_late" : "task.finish_late") :
                destination ? "task.delivery_ok" : "task.finish_ok";
            string steps = display.Ui(travelShown ? "task.arrive" : "task.estimate", When(display, arrival, now));
            if (finish != arrival || destination)
                steps = display.Ui(destination ? "task.delivery" : "task.finish", steps, When(display, finish, now));
            var projected = new TaskForecast(row.Identity, display.Ui("task.forecast", row.Title, steps, display.Ui(outcome)), late);
            // Prefer an actual conflict to a shorter deadline that can still be met.
            if (late) return projected;
            if (destination) direct ??= projected;
            else if (row.Urgency == 0) first ??= projected;
        }
        return direct ?? first;
    }

    private static string When(DataText display, long at, long now)
    {
        long days = at / ClockState.TimeSlotsPerDay - now / ClockState.TimeSlotsPerDay;
        string slot = ClockFormatter.FormatTimeSlot((TimeSlot)(at % ClockState.TimeSlotsPerDay), display);
        return days switch
        {
            0 => slot,
            1 => display.Ui("task.tomorrow", slot),
            _ => display.Ui("task.later", days, slot)
        };
    }

    // Never ask the event pump to check expiration: it can consume timer entries.
    private IEnumerable<Candidate> Read(string locale, string? only = null)
    {
        if (!Enabled || session.Execution.IsTerminal || session.State.Story.Tasks.Count == 0) return [];
        var display = Display(locale);
        locale = display.Locale;
        var state = session.State;
        var now = GetTotalTimeSlots(state.Clock);
        ReadingConditionFrame? frame = null;
        var rows = new List<Candidate>();
        foreach (var rule in session.ContentRepository.TaskReminders.Entries.Values)
        {
            if (only != null && only != rule.Key) continue;
            if (state.Story.FindTask(rule.Task) is not { Status: "waiting" } task ||
                task.Stage != rule.Stage || task.Target != rule.Target) continue;
            var timer = task.Deadline;
            if (timer != null && IsDue(now, timer)) continue;
            frame ??= session.Conditions.Capture(ReadingContext.Game);
            try
            {
                if (!rule.Visible.Select(frame.Evaluate)) continue;
                var title = frame.BindText(rule.Title).Render(ReadingLayout.Label, locale);
                if (title.Diagnostic != null || string.IsNullOrWhiteSpace(title.PlainText)) continue;
                var detail = rule.Detail == null ? null : frame.BindText(rule.Detail).Render(ReadingLayout.Body, locale);
                string? body = detail?.Diagnostic == null ? detail?.PlainText : null;
                int priority = rule.Priority.Select(frame.Evaluate);
                long due = timer == null ? long.MaxValue : GetTotalTimeSlots(timer.DeadlineAt);
                long left = due - now;
                int urgency = timer == null ? 2 : left <= rule.UrgentSlots ? 0 : 1;
                string remaining = timer == null ? display.Ui("task.no_limit") :
                    left == 0 ? display.Ui("task.last_slot") : display.Ui("task.remaining", left);
                string summary = display.Ui(urgency == 0 ? "task.urgent" : "task.summary", title.PlainText, remaining);
                string deadline = timer == null ? "" : display.Ui(
                    timer.Inclusive ? "task.deadline_before" : "task.deadline_through", When(display, due, now));
                string delivery = rule.DeliverySlots == 0 ? "" : display.Ui("task.extra", rule.DeliverySlots);
                var identity = new InfoIdentity("task", rule.Key, task.Revision.ToString(), session.Generation.ToString());
                rows.Add(new(rule, identity, title.PlainText, timer, due, urgency, priority,
                    summary, summary + deadline + delivery + (body == null ? "" : "\n\n" + body)));
            }
            catch (Exception e) when (e is ExpressionException or InvalidOperationException)
            {
                // An unavailable public condition must not disclose even a title or a count.
                continue;
            }
        }
        return rows.OrderBy(r => r.Urgency).ThenBy(r => r.Due).ThenByDescending(r => r.Priority)
            .ThenBy(r => r.Rule.Key, StringComparer.Ordinal);
    }
}
