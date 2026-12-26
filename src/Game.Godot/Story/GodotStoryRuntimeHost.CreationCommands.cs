using Game.Application;
using Game.Godot.UI;
using Game.Godot.Resources;

namespace Game.Godot.Story;

public sealed partial class GodotStoryRuntimeHost : IStoryNameHost
{
	public async ValueTask<(string Value, bool Edited)> AskNameAsync(string characterId, string initial, CancellationToken token) =>
		await UIRoot.Instance.ShowInputNamePanelAsync(characterId, initial, token);

	[StoryCommand("select_sect", "select_menpai")]
	private static async ValueTask ExecuteSelectSectAsync(CancellationToken cancellationToken)
	{
		var sect = await UIRoot.Instance.ShowSelectSectScreenAsync(cancellationToken);
		cancellationToken.ThrowIfCancellationRequested();
		if (string.IsNullOrWhiteSpace(sect.StoryId))
		{
			throw new InvalidOperationException($"Sect '{sect.Id}' does not define an entry story.");
		}

		await Game.StoryService.ExecuteAsync(sect.StoryId, cancellationToken: cancellationToken);
	}

	[StoryCommand("input_name")]
	private static async ValueTask ExecuteInputNameAsync(
		string characterId,
		string defaultName = "",
		CancellationToken cancellationToken = default)
	{
		var name = await UIRoot.Instance.ShowInputNamePanelAsync(characterId, defaultName, cancellationToken);
		cancellationToken.ThrowIfCancellationRequested();
		Game.PartyService.RenameOrCreateReserve(characterId, name.Value);
	}

	[StoryCommand("select_portrait", "select_head")]
	private static async ValueTask ExecuteSelectHeadAsync(
		string characterId, string sourceMod = "", CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		using var request = new PortraitSelection(UIRoot.Instance, characterId, sourceMod ?? string.Empty);
		var head = await UIRoot.Instance.ShowSelectHeadPanelAsync(request, cancellationToken);
		cancellationToken.ThrowIfCancellationRequested();
		if (!request.TryApply(head)) throw new OperationCanceledException("头像选择已失效。", cancellationToken);
	}

	[StoryCommand("roll_stats")]
	private static ValueTask ExecuteRollStatsAsync(CancellationToken cancellationToken) =>
		new(UIRoot.Instance.ShowRollStatsPanelAsync("主角", cancellationToken));
}
