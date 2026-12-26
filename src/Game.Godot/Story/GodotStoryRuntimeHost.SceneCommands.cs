using Game.Application;
using Game.Core.Model;
using Game.Core.Story;
using Game.Godot.UI;

namespace Game.Godot.Story;

public sealed partial class GodotStoryRuntimeHost
{
	[StoryCommand("story")]
	private static async ValueTask<StoryCommandResult> ExecuteStoryAsync(string storyId, CancellationToken cancellationToken)
	{
		var session = Game.Session;
		var state = session.State;
		var wasStoryPresentationActive = UIRoot.Instance.IsStoryPresentationActive;
		if (!wasStoryPresentationActive)
		{
			UIRoot.Instance.SetStoryPresentationActive(true);
		}

		try
		{
			var outcome = await Game.StoryService.ExecuteAsync(storyId, cancellationToken: cancellationToken);
			return outcome == StoryOutcome.Completed ? StoryCommandResult.None : StoryCommandResult.End(outcome);
		}
		finally
		{
			if (!wasStoryPresentationActive && ReferenceEquals(session, Game.Session) &&
				ReferenceEquals(state, session.State) && global::Godot.GodotObject.IsInstanceValid(UIRoot.Instance))
			{
				UIRoot.Instance.SetStoryPresentationActive(false);
			}
		}
	}

	[StoryCommand("map", "set_map", "tutorial")]
	private static ValueTask ExecuteMapAsync(string mapId, params string[] locationIds)
	{
		if (locationIds.Length > 1)
		{
			throw new InvalidOperationException("Map command accepts at most one location id.");
		}

		if (locationIds.Length == 0)
		{
			World.Instance.EnterMap(mapId);
		}
		else
		{
			World.Instance.EnterMap(mapId, locationIds[0]);
		}

		return ValueTask.CompletedTask;
	}

	[StoryCommand("shop")]
	private static ValueTask ExecuteShopAsync(string shopId, CancellationToken cancellationToken) =>
		new(UIRoot.Instance.ShowShopPanelAsync(shopId, cancellationToken));

	[StoryCommand("chest", "xiangzi")]
	private static ValueTask ExecuteChestAsync(CancellationToken cancellationToken) =>
		new(UIRoot.Instance.ShowChestPanelAsync(cancellationToken));

	[StoryCommand("background")]
	private static ValueTask ExecuteBackgroundAsync(string backgroundId)
	{
		World.Instance.SetBackground(backgroundId);
		return ValueTask.CompletedTask;
	}
}
