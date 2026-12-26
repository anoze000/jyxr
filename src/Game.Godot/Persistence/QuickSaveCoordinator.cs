using Game.Application;
using Game.Godot.UI;
using Godot;

namespace Game.Godot.Persistence;

public partial class QuickSaveCoordinator : Node
{
	private static readonly StringName QuickSaveAction = new("quick_save");
	private static readonly StringName QuickLoadAction = new("quick_load");
	private readonly LocalSaveStore _saveStore = new();

	public override void _UnhandledKeyInput(InputEvent @event)
	{
		var isQuickSave = @event.IsActionPressed(QuickSaveAction);
		var isQuickLoad = @event.IsActionPressed(QuickLoadAction);
		if (!isQuickSave && !isQuickLoad)
		{
			return;
		}

		GetViewport().SetInputAsHandled();
		if (!CanUseQuickSaveOrLoad())
		{
			return;
		}

		if (isQuickSave)
		{
			Save();
			return;
		}

		LoadAsync();
	}

	private static bool CanUseQuickSaveOrLoad() =>
		Game.IsInitialized &&
		Game.IsDesktopPlatform &&
		!GameFlow.IsMainMenuActive &&
		!UIRoot.Instance.IsStoryPresentationActive &&
		!UIRoot.Instance.IsBattleActive;

	private void Save()
	{
		if (!Game.Session.Execution.CanSave) return;
		if (Game.State.Adventure.NoRegret)
		{
			UIRoot.Instance.ShowToast(Game.Ui["code.quicksavecoordinator_0001"], ToastTone.Error);
			return;
		}

		try
		{
			_saveStore.SaveCurrentSession(LocalSaveId.Quick);
			Game.Audio.PlaySfx("音效.装备");
			UIRoot.Instance.ShowToast(Game.Ui["code.quicksavecoordinator_0002"]);
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Quick save failed.", exception);
		}
	}

	private async void LoadAsync()
	{
		try
		{
			if (!_saveStore.TryLoad(LocalSaveId.Quick, out var envelope, out var reason) || envelope is null)
			{
				if (reason == LocalSaveReadFailureReason.PrimaryGameMismatch)
					UIRoot.Instance.ShowSuggestion(Game.Ui["save.foreign"]);
				return;
			}

			if (Application.Mods.SavePolicy.RequiresUpgrade(Game.ActiveModLoadout, envelope.Mods))
			{
				UIRoot.Instance.ShowSuggestion(Game.Ui["save.upgrade_menu"]);
				return;
			}
			var owner = Game.CaptureOwner();
			if (!await SaveLoadWarningCoordinator.ConfirmAsync(envelope) || !owner.IsAlive(this) || !CanUseQuickSaveOrLoad())
			{
				return;
			}

			GameFlow.LoadSave(envelope.SaveGame);
			Game.Audio.PlaySfx("音效.装备");
			UIRoot.Instance.ShowToast(Game.Ui["code.quicksavecoordinator_0004"]);
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Quick load failed.", exception);
		}
	}
}
