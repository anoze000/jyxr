using Game.Core.Story;

namespace Game.Application;

internal sealed class FoundationCommands(GameSession session, StoryVariableMutationService? variables = null)
{
    [ExpressionFunction("has_mark")]
    public bool HasMark(string actor, string key, bool activeOnly = false) =>
        session.State.Party.TryGetCharacter(actor, out var c) && c.HasMark(key, activeOnly);

    [StoryCommand("award_mark")]
    public void Award(string actor, string key, string route, string result)
    {
        variables!.ValidateTextResult(result);
        var state = session.State;
        var status = state.Party.TryGetMember(actor, out var c)
            ? c.AwardMark(key, route, state.Inventory) : "missing";
        variables.Assign(result, ExpressionValue.FromString(status));
        if (status != "applied" || state != session.State) return;
        session.Events.Publish(new CharacterChangedEvent(actor));
        if (route == "book" && state == session.State) session.Events.Publish(new InventoryChangedEvent());
    }

    [StoryCommand("activate_mark")]
    public void Activate(string actor, string key, bool active, string result)
    {
        variables!.ValidateTextResult(result);
        var state = session.State;
        var status = state.Party.TryGetMember(actor, out var c) ? c.SetMark(key, active) : "missing";
        variables.Assign(result, ExpressionValue.FromString(status));
        if (status == "applied" && state == session.State) session.Events.Publish(new CharacterChangedEvent(actor));
    }
}
