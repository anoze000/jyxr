using System.Globalization;
using Game.Application;
using Godot;

namespace Game.Godot.UI;

public partial class GameOverScreen : Control
{
	private Label _dateLabel = null!;
	private Label _deathInfoLabel = null!;
	private TextureButton _restartButton = null!;
	private TextureButton _loadGameButton = null!;
	private TextureButton _exitButton = null!;
	private IDisposable? _saveLoadedSubscription;
	private bool _isStarting;
	private Game.StateOwner _owner;
	private bool Active => !_isStarting && _owner.IsAlive(this) && UIRoot.Instance.CanRestoreFocus(this);

	public override void _Ready()
	{
		_owner = Game.CaptureOwner();
		_dateLabel = GetNode<Label>("%DateLabel");
		_deathInfoLabel = GetNode<Label>("%DeathInfoLabel");
		_restartButton = GetNode<TextureButton>("%RestartButton");
		_loadGameButton = GetNode<TextureButton>("%LoadGameButton");
		_exitButton = GetNode<TextureButton>("%ExitButton");

		var title = GetNode<Label>("ContentRoot/TitileLabel");
		var prompt = GetNode<Label>("ContentRoot/PromptLabel");
		JianghuBook.Place(title, 120, 30, 1680, 109);
		title.HorizontalAlignment = HorizontalAlignment.Center;
		JianghuTheme.Caption(title, 62, true);
		JianghuBook.Place(prompt, 990, 331, 820, 186);
		JianghuBook.Place(_deathInfoLabel, 990, 538, 820, 205);
		foreach (var line in new[] { _dateLabel, prompt, _deathInfoLabel })
		{
			JianghuTheme.Caption(line, line == _dateLabel ? 36 : 48, line == _deathInfoLabel);
			line.HorizontalAlignment = HorizontalAlignment.Center;
			line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		}
		JianghuTheme.Field(this, "defeat");
		foreach (var button in new[] { _restartButton, _loadGameButton, _exitButton })
			JianghuTheme.InkAction(button, 44);
		Game.OnLanguageChanged(this, Refresh);
		_restartButton.GrabFocus();
		_restartButton.Pressed += OnRestartPressed;
		_loadGameButton.Pressed += OnLoadGamePressed;
		_exitButton.Pressed += OnExitPressed;
		_saveLoadedSubscription = Game.Session.Events.Subscribe<SaveLoadedEvent>(OnSaveLoaded);

		UIRoot.Instance.SetHudSuppressed(true);
		Refresh();
	}

	public override void _ExitTree()
	{
		_saveLoadedSubscription?.Dispose();
		_saveLoadedSubscription = null;
	}

	private void Refresh()
	{
		GetNode<Label>("ContentRoot/TitileLabel").Text = Game.Display.Ui("panel.defeat");
		GetNode<Label>("ContentRoot/PromptLabel").Text = Game.Display.Ui("panel.death");
		_restartButton.GetNode<Label>("Label").Text = Game.Display.Ui("panel.retry");
		_loadGameButton.GetNode<Label>("Label").Text = Game.Display.Ui("panel.load");
		_exitButton.GetNode<Label>("Label").Text = Game.Display.Ui("panel.sleep");
		_dateLabel.Text = DateTime.Now.ToString("yyyy/M/d", CultureInfo.InvariantCulture);
		JianghuBook.Place(_dateLabel, 990, 186, 820, 85);
		_deathInfoLabel.Text = Game.Display.Ui("hud.death", Game.Profile.DeathCount);
	}

	private async void OnRestartPressed()
	{
		if (!Active)
		{
			return;
		}

		_isStarting = true;
		SetButtonsDisabled(true);
		
		try
		{
			await GameFlow.StartNewGameAsync();
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Restart failed.", exception);
			if (!GodotObject.IsInstanceValid(this) || !IsInsideTree() || IsQueuedForDeletion()) return;
			_isStarting = false;
			SetButtonsDisabled(false);
			UIRoot.Instance.ShowSuggestion(Game.Display.Ui("panel.unexpected"));
		}
	}

	private void OnLoadGamePressed()
	{
		if (Active) UIRoot.Instance.ShowSaveSlotSelectionPanel(SaveSlotPanelMode.Load);
	}

	private void OnExitPressed() { if (Active) GetTree().Quit(); }

	private void OnSaveLoaded(SaveLoadedEvent _)
	{
		UIRoot.Instance.SetHudSuppressed(false);
		UIRoot.Instance.ShowHud();
		QueueFree();
	}

	private void SetButtonsDisabled(bool disabled)
	{
		_restartButton.Disabled = disabled;
		_loadGameButton.Disabled = disabled;
		_exitButton.Disabled = disabled;
	}
}
