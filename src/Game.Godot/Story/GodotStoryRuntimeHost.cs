using Game.Application;
using Game.Core.Model;
using Game.Core.Story;
using Game.Godot.UI;

namespace Game.Godot.Story;

public sealed partial class GodotStoryRuntimeHost : IRuntimeHost, IReadingDocumentHost, IStoryOptionFeedback, ISpecialBattleRuntimeHost, IApplicationRuntimeHost, IMiniGameRuntimeHost
{
	public ValueTask PresentDocumentAsync(ReadingDocumentPage page, CancellationToken token) =>
		ReadingDocumentWindow.PresentAsync(UIRoot.Instance, page, token);

	public void ShowReceipt(string text) => UIRoot.Instance.ShowToast(text);

	public ValueTask DialogueAsync(DialogueContext dialogue, CancellationToken cancellationToken) =>
		new(UIRoot.Instance.ShowDialogueAsync(dialogue.Speaker, dialogue.Text, cancellationToken, dialogue.Reading,
			dialogue.SpeakerLabel, dialogue.LineKey, dialogue.SubtitleLocale));

	public async ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken cancellationToken)
	{
		if (choice.SpeakerLabel is { } label)
			choice = choice with { PromptText = $"{label}：{choice.PromptText}" };
		if (choice.Page != null)
			return await UIRoot.Instance.ShowStoryOptionsAsync(choice, cancellationToken)
				?? choice.CancelIndex ?? throw new InvalidOperationException("必选剧情没有返回分支。");
		if (choice.CancelIndex is int cancel)
		{
			var index = await UIRoot.Instance.ShowCancelableChoicesAsync(choice.PromptSpeaker, choice.PromptText,
				choice.Options.Select(static option => option.Text).ToArray(), choice.Style, cancellationToken);
			return index.HasValue ? choice.Options[index.Value].Index : cancel;
		}
		var visibleIndex = await UIRoot.Instance.ShowChoicesAsync(
			choice.PromptSpeaker,
			choice.PromptText,
			choice.Options.Select(static option => option.Text).ToArray(),
			choice.Style,
			cancellationToken);
		return choice.Options[visibleIndex].Index;
	}

	public async ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(battle);
		IReadOnlyList<string> selectedCharacterIds;
		if (battle.Instance is { Entry.Parameters.Deployment: not null } instance)
		{
			var owner = Game.CaptureOwner();
			var plan = Game.BattleService.GetDeployment(instance);
			var selection = await UIRoot.Instance.ChooseDeploymentAsync(battle.BattleId, plan, cancellationToken);
			cancellationToken.ThrowIfCancellationRequested();
			if (!owner.IsCurrent || selection == null) return BattleOutcome.Cancel;
			if (plan.Validate(selection) is { } error)
			{
				await UIRoot.Instance.ShowDialogueAsync("旁白", error, cancellationToken);
				return BattleOutcome.Cancel;
			}
			selectedCharacterIds = selection;
		}
		else
			selectedCharacterIds = await UIRoot.Instance.ShowCombatantSelectPanelAsync(battle.BattleId, cancellationToken);
		cancellationToken.ThrowIfCancellationRequested();
		var isWin = await UIRoot.Instance.ShowBattleScreenAsync(
			new OrdinaryBattleRequest(battle.BattleId, selectedCharacterIds.ToArray()) { Instance = battle.Instance },
			cancellationToken);
		return isWin ? BattleOutcome.Win : BattleOutcome.Lose;
	}

	public async ValueTask<InventoryEntry?> SelectEquipmentAsync(
		IReadOnlyList<InventoryEntry> entries, EquipmentSelectionPurpose purpose,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(entries);
		return await UIRoot.Instance.ShowRefinementEquipmentSelectionPanelAsync(entries, purpose, cancellationToken);
	}

	public async ValueTask<IReadOnlyList<string>> SelectCombatantsAsync(
		CombatantSelectionRequest request,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		return await UIRoot.Instance.ShowCombatantSelectPanelAsync(
			request.BattleId,
			request.ForbiddenCharacterIds,
			cancellationToken);
	}

	public async ValueTask<bool> RunBattleAsync(
		SpecialBattleRequest request,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		return await UIRoot.Instance.ShowBattleScreenAsync(request, cancellationToken);
	}

	public ValueTask<int> RunLightnessTrainingAsync(CancellationToken cancellationToken) =>
		new(UIRoot.Instance.ShowLightnessTrainingScreenAsync(cancellationToken));

	public ValueTask<(int Score, IReadOnlyDictionary<string, int> ItemCounts)> RunStrengthTrainingAsync(
		IReadOnlyList<string> itemIds,
		CancellationToken cancellationToken) =>
		new(UIRoot.Instance.ShowStrengthTrainingScreenAsync(itemIds, cancellationToken));

	public ValueTask PlayEffectAsync(string effectId, CancellationToken cancellationToken) => ExecuteEffectAsync(effectId);

}
