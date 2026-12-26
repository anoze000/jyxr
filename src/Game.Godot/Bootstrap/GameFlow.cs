using Game.Application;
using Game.Core.Definitions;
using Game.Core.Persistence;
using Game.Core.Story;
using Game.Godot.UI;
using Godot;

namespace Game.Godot;

public static class GameFlow
{
	public const string MainMenuScenePath = "res://scenes/main_menu/main_menu.tscn";
	public static bool IsMainMenuActive =>
		Engine.GetMainLoop() is SceneTree { CurrentScene: MainMenu { Visible: true } };

	public static async Task StartNewGameAsync(CancellationToken cancellationToken = default, string? opening = null)
	{
		Game.SessionFlowService.StartNewGame();
		World.Instance.PlayTime.StartGameplay();
		await StartOpeningStoryAsync(cancellationToken, opening);
	}

	public static async Task RestartCurrentRoundAsync(CancellationToken cancellationToken = default)
	{
		Game.SessionFlowService.RestartCurrentRound();
		World.Instance.PlayTime.StartGameplay();
		await StartOpeningStoryAsync(cancellationToken);
	}

	public static async Task StartNextRoundAsync(CancellationToken cancellationToken = default)
	{
		Game.SessionFlowService.StartNextRound();
		World.Instance.PlayTime.StartGameplay();
		await StartOpeningStoryAsync(cancellationToken);
	}

	public static void LoadSave(SaveGame saveGame)
	{
		ArgumentNullException.ThrowIfNull(saveGame);

		if (saveGame.Location is null || string.IsNullOrWhiteSpace(saveGame.Location.CurrentMapId)
			|| !Game.ContentRepository.TryGetMap(saveGame.Location.CurrentMapId, out _))
		{
			throw new InvalidDataException("存档所在地图不存在，请检查已启用的 MOD。");
		}
		Game.SaveGameService.LoadSave(saveGame);
		World.Instance.PlayTime.StartGameplay();
		UIRoot.Instance.ResetPresentationAfterLoad();

		if (Engine.GetMainLoop() is SceneTree { CurrentScene: MainMenu mainMenu })
		{
			mainMenu.Hide();
		}

		UIRoot.Instance.SetHudSuppressed(false);
		UIRoot.Instance.ShowHud();
	}

	public static void ReturnToMainMenu()
	{
		Game.Session.Execution.End(StoryOutcome.MainMenu);
		World.Instance.PlayTime.StopGameplay();
		UIRoot.Instance.ClosePanel();
		UIRoot.Instance.SetHudSuppressed(true);
		UIRoot.Instance.SetStoryPresentationActive(false);
		if (Game.ContentRepository.Sounds.Resolve(new(SoundEvent.Menu), SoundChannel.Music) == null)
			Game.Audio.PlayBgm(Game.Config.MainMenuMusic);

		if (Engine.GetMainLoop() is not SceneTree tree)
		{
			throw new InvalidOperationException("Godot scene tree is not available.");
		}

		EnterMainMenu(tree);
	}

	internal static void EnterMainMenu(SceneTree tree)
	{
		var error = tree.ChangeSceneToFile(MainMenuScenePath);
		if (error != Error.Ok)
		{
			throw new InvalidOperationException($"Changing to main menu failed: {error}.");
		}
	}

	public static void GameOver()
	{
		World.Instance.PlayTime.StopGameplay();
		UIRoot.Instance.ShowGameOverScreen();
	}

	public static void GameComplete()
	{
		World.Instance.PlayTime.StopGameplay();
		UIRoot.Instance.ShowGameFinScreen();
	}

	private static async Task StartOpeningStoryAsync(CancellationToken cancellationToken, string? opening = null)
	{
		UIRoot.Instance.ClosePanel();
		UIRoot.Instance.SetHudSuppressed(false);
		UIRoot.Instance.SetStoryPresentationActive(true);
		
		var storyId = opening ?? Game.Config.InitialStorySegmentId;
		var session = Game.Session;
		var state = session.State;
		try
		{
			var outcome = await session.StoryService.ExecuteAsync(storyId, cancellationToken: cancellationToken);
			if (outcome == StoryOutcome.Completed && ReferenceEquals(session, Game.Session) && ReferenceEquals(state, session.State))
			{
				session.Execution.RequestAutoSave($"story '{storyId}' completed");
			}
		}
		finally
		{
			if (ReferenceEquals(session, Game.Session) && ReferenceEquals(state, session.State))
			{
				UIRoot.Instance.SetStoryPresentationActive(false);
			}
		}
	}
}
