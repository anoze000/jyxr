using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Story;

namespace Game.Application;

internal sealed class PartyTransferCommands(
    GameSession session, IRuntimeHost host, StoryVariableMutationService variables)
{
    [StoryCommand(Mods.ModCapabilities.TransferCommand)]
    public async ValueTask Transfer(
        string action, string group, string result, string characterId, int memberLimit = 0,
        CancellationToken cancellationToken = default)
    {
        var recall = action switch
        {
            "reserve" => false,
            "recall" => true,
            _ => throw new ArgumentException("party_transfer 操作必须是 reserve 或 recall。"),
        };
        if (!(recall && group == "*") && !Party.IsReserveGroup(group))
            throw new ArgumentException("需要明确的暂离分组；只有召回可使用 * 查询所有分组。");
        ArgumentException.ThrowIfNullOrWhiteSpace(characterId);
        ArgumentOutOfRangeException.ThrowIfNegative(memberLimit);
        variables.ValidateTextResult(result);
        using var request = session.Execution.BeginRequest("party_transfer", cancellationToken);
        var party = request.State.Party;
        var revision = party.MembershipRevision;
        request.Ticket.Revision = revision;
        request.Ticket.Target = characterId;
        void Finish(string code)
        {
            if (request.Complete(code)) variables.Assign(result, ExpressionValue.FromString(code));
        }

        bool Eligible(CharacterInstance actor) =>
            actor.Id != Party.HeroCharacterId &&
            (characterId == "*" || actor.Id == characterId) &&
            (!recall || party.GetReserveGroup(actor.Id) is { } current && (group == "*" || current == group));
        bool Full() => recall && memberLimit > 0 && party.Members.Count >= memberLimit;

        var candidates = (recall ? party.Reserves : party.Members).Where(Eligible).ToArray();
        if (candidates.Length == 0 || Full())
        {
            Finish(candidates.Length == 0 ? "empty" : "full");
            return;
        }

        var selected = 0;
        if (characterId == "*")
        {
            var choices = candidates.Select((actor, index) =>
                new ChoiceOptionView(index, $"{session.Display.Name(actor)}（{actor.Id}）")).ToList();
            choices.Add(new ChoiceOptionView(candidates.Length, session.Display.Ui("choice.cancel")));
            selected = await request.WaitAsync(host.ChooseOptionAsync(new ChoiceContext(
                "", recall ? session.Display.Ui("craft.recall") : session.Display.Ui("craft.reserve"), choices), request.Token));
            if (!request.IsCurrent) return;
            variables.ValidateTextResult(result);
            if ((uint)selected > (uint)candidates.Length)
                throw new InvalidOperationException("暂离菜单返回了无效的选项。");
            if (selected == candidates.Length)
            {
                Finish("cancelled");
                return;
            }
        }

        var target = candidates[selected];
        request.Ticket.Target = target.Id;
        if (!ReferenceEquals(party, request.State.Party) || revision != party.MembershipRevision ||
            !party.TryGetCharacter(target.Id, out var current) ||
            !ReferenceEquals(current, target) || !Eligible(target) || Full())
        {
            Finish(Full() ? "full" : "stale");
            return;
        }

        var moved = recall ? party.MoveToMembers(target.Id) : party.MoveToReserveGroup(target.Id, group);
        Finish(moved ? "moved" : "stale");
        if (moved && request.IsCurrent) session.Events.Publish(new PartyChangedEvent());
    }
}
