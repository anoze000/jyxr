using Game.Application;
using Game.Application.Mods;
using Game.Godot.Persistence;
using Godot;

namespace Game.Godot.UI;

public enum SaveSlotPanelMode
{
	Save,
	Load,
	Delete,
}

public partial class SaveSlotSelectionPanel : JyPanel
{
	private sealed record Slot(LocalSaveSummary Summary, string MapName);

	private readonly LocalSaveStore _saveStore = new();
	private Game.StateOwner _owner;
	private Slot[] _slots = [];
	private LocalSaveId? _latestId;
	private bool _busy;

	private SaveSlotPanelMode _mode;
	private PackedScene _slotCardScene = null!;
	private VirtualGrid _slotsGrid = null!;
	private Label _titleLabel = null!;
	private Label _subtitleLabel = null!;
	private LineEdit _slotText = null!;
	private Label _emptyLabel = null!;
	private CheckBox _skipConfirmationCheckBox = null!;

	public void Configure(SaveSlotPanelMode mode) => _mode = mode;

	public override void _Ready()
	{
		base._Ready();

		_owner = Game.CaptureOwner();
		_titleLabel = GetNode<Label>("%TitleLabel");
		_subtitleLabel = GetNode<Label>("%SubtitleLabel");
		_slotText = GetNode<LineEdit>("%SlotText");
		_emptyLabel = GetNode<Label>("%EmptyLabel");
		_skipConfirmationCheckBox = GetNode<CheckBox>("%SkipConfirmationCheckBox");
		_slotsGrid = GetNode<VirtualGrid>("%SlotsGrid");
		_slotCardScene = GD.Load<PackedScene>("res://scenes/ui/save_load/save_slot_card.tscn");

		JianghuBook.LabelStyle(_titleLabel, true);
		JianghuBook.LabelStyle(_subtitleLabel);
		JianghuBook.LabelStyle(_emptyLabel);
		JianghuBook.Place(_titleLabel, 229, 123, 605, 74);
		JianghuBook.Place(_subtitleLabel, 232, 206, 1456, 52);
		JianghuBook.Place(_slotText, 817, 143, 660, 66);
		JianghuBook.Place(_slotsGrid.GetParent<ScrollContainer>(), 268, 261, 1384, 603);
		JianghuBook.Place(_skipConfirmationCheckBox, 262, 864, 1120, 76);
		_skipConfirmationCheckBox.AddThemeFontSizeOverride("font_size", 29);
		_skipConfirmationCheckBox.AddThemeColorOverride("font_color", new Color("AA4128"));
		_skipConfirmationCheckBox.AddThemeStyleboxOverride("normal", JianghuTheme.Flat(new("F3E4C5"), new("9A653C"), 1, 9));
		foreach (var state in new[] { "hover", "pressed", "hover_pressed", "focus" })
			_skipConfirmationCheckBox.AddThemeColorOverride($"font_{state}_color", new Color("FFF1CE"));
		_slotsGrid.CellSize = new(650, 288);
		_slotsGrid.Separation = new(32, 18);
		JianghuBook.Open(this, "saves", Presentation.Reading.VisualArea.Journal);
		void Localize()
		{
			_skipConfirmationCheckBox.Text = Game.Ui["ui.save_slot_selection_panel.text_0003"];
			_emptyLabel.Text = Game.Ui["ui.save_slot_selection_panel.text_0004"];
			ApplyModeText();
			RefreshSlots();
		}
		Localize();
		Game.OnLanguageChanged(this, Localize);
		if (!Game.IsMobilePlatform) _slotText.GrabFocus();
		if (_mode != SaveSlotPanelMode.Save)
			_slotText.TextChanged += _ => ApplyFilter(resetScroll: true);
	}

	private void ApplyModeText()
	{
		_slotText.PlaceholderText = _mode == SaveSlotPanelMode.Save
			? Game.Ui["code.saveslotselectionpanel_0001", SaveMetadata.MaxNoteLength]
			: Game.Ui["code.saveslotselectionpanel_0002"];
		switch (_mode)
		{
			case SaveSlotPanelMode.Save:
				_titleLabel.Text = Game.Ui["code.saveslotselectionpanel_0003"];
				_subtitleLabel.Text = Game.Ui["code.saveslotselectionpanel_0004"];
				_skipConfirmationCheckBox.Show();
				return;
			case SaveSlotPanelMode.Load:
				_titleLabel.Text = Game.Ui["code.saveslotselectionpanel_0005"];
				_subtitleLabel.Text = Game.Ui["code.saveslotselectionpanel_0006"];
				_skipConfirmationCheckBox.Hide();
				return;
			case SaveSlotPanelMode.Delete:
				_titleLabel.Text = Game.Ui["code.saveslotselectionpanel_0007"];
				_subtitleLabel.Text = Game.Ui["code.saveslotselectionpanel_0008"];
				_skipConfirmationCheckBox.Show();
				return;
			default:
				throw new InvalidOperationException($"Unsupported save slot panel mode: {_mode}");
		}
	}

	private void RefreshSlots()
	{
		var summaries = GetAllSaveIds().Select(_saveStore.GetSummary).ToArray();
		_latestId = ResolveMostRecentNonAutoSaveId(summaries);
		_slots = summaries
			.Where(summary => _mode != SaveSlotPanelMode.Save || summary.SaveId.Kind == LocalSaveKind.Manual)
			.Select(summary => new Slot(summary,
				summary.CanLoad ? SaveSlotCard.ResolveMapName(summary.CurrentMapId) : string.Empty))
			.ToArray();
		ApplyFilter(resetScroll: false);
	}

	private void ApplyFilter(bool resetScroll)
	{
		if (!_owner.IsAlive(this)) return;
		var query = _mode == SaveSlotPanelMode.Save ? string.Empty : _slotText.Text.Trim();
		var visible = query.Length == 0 ? _slots
			: _slots.Where(slot => slot.Summary.MatchesSearch(query, slot.MapName)).ToArray();
		if (resetScroll) _slotsGrid.GetParent<ScrollContainer>().ScrollVertical = 0;
		_emptyLabel.Visible = visible.Length == 0;
		_slotsGrid.SetItems(visible, CreateSlotCard, (card, slot, _) =>
			card.Configure(slot.Summary, _mode, slot.Summary.SaveId == _latestId, slot.MapName));
	}

	private static LocalSaveId? ResolveMostRecentNonAutoSaveId(IEnumerable<LocalSaveSummary> summaries) =>
		summaries
			.Where(summary =>
				summary.SaveId.Kind != LocalSaveKind.Auto &&
				summary.CanLoad &&
				summary.SavedAtUtc.HasValue)
			.OrderByDescending(summary => summary.SavedAtUtc)
			.ThenBy(summary => summary.SaveId.Kind == LocalSaveKind.Quick ? 0 : 1)
			.ThenBy(summary => summary.SaveId.SlotIndex)
			.Select(summary => summary.SaveId)
			.FirstOrDefault();

	private static IEnumerable<LocalSaveId> GetAllSaveIds()
	{
		yield return LocalSaveId.Auto;
		yield return LocalSaveId.Quick;

		for (var slotIndex = 1; slotIndex <= LocalSaveStore.SlotCount; slotIndex++)
		{
			yield return LocalSaveId.Manual(slotIndex);
		}
	}

	private SaveSlotCard CreateSlotCard()
	{
		var instance = _slotCardScene.Instantiate();
		if (instance is SaveSlotCard card)
		{
			LocalSaveId? down = null;
			card.ButtonDown += () => down = card.SaveId;
			card.Pressed += () =>
			{
				if (!card.Disabled && card.IsVisibleInTree() && down == card.SaveId) OnSaveCardPressed(card.SaveId);
				down = null;
			};
			return card;
		}

		instance.QueueFree();
		throw new InvalidOperationException("Save slot card scene root must be SaveSlotCard.");
	}

	private async void OnSaveCardPressed(LocalSaveId saveId)
	{
		if (_busy || !_owner.IsAlive(this) || !UIRoot.Instance.CanRestoreFocus(this)) return;
		_busy = true;
		try
		{
			if (_mode == SaveSlotPanelMode.Save)
			{
				await SaveAsync(saveId);
				return;
			}

			if (_mode == SaveSlotPanelMode.Delete)
			{
				await DeleteAsync(saveId);
				return;
			}

			await LoadAsync(saveId);
		}
		catch (Exception exception)
		{
			if (!_owner.IsAlive(this)) return;
			Game.Logger.Error($"Save action failed: mode={_mode}, save={saveId}", exception);
			UIRoot.Instance.ShowSuggestion(Game.Ui["save.failed"]);
		}
		finally
		{
			_busy = false;
		}
	}

	private async Task SaveAsync(LocalSaveId saveId)
	{
		string? note;
		try
		{
			note = SaveMetadata.NormalizeNote(_slotText.Text);
		}
		catch (ArgumentException)
		{
			_slotText.GrabFocus();
			UIRoot.Instance.ShowSuggestion(Game.Ui["save.note_long", SaveMetadata.MaxNoteLength]);
			return;
		}
		if (Game.State.Adventure.NoRegret || saveId.Kind != LocalSaveKind.Manual ||
			!await MayReplaceAsync(saveId, false) || Game.State.Adventure.NoRegret) return;
		_saveStore.SaveCurrentSession(saveId, note);
		if (!_owner.IsAlive(this)) return;
		Game.Audio.PlaySfx("音效.装备");
		UIRoot.Instance.ShowToast(Game.Ui["code.saveslotselectionpanel_0011", saveId.Title]);
		UIRoot.Instance.CloseMainPanel();
	}

	private async Task DeleteAsync(LocalSaveId saveId)
	{
		if (!await MayReplaceAsync(saveId, true)) return;
		if (!_saveStore.Delete(saveId))
		{
			UIRoot.Instance.ShowSuggestion(Game.Ui["save.missing", saveId.Title]);
			RefreshSlots();
			return;
		}

		UIRoot.Instance.ShowToast(Game.Ui["code.saveslotselectionpanel_0014", saveId.Title]);
		Game.Audio.PlaySfx("音效.装备");
		RefreshSlots();
	}

	private async Task LoadAsync(LocalSaveId saveId)
	{
		var current = JianghuBook.Capture(this);
		var revision = _saveStore.Revision(saveId);
		if (!_saveStore.TryLoad(saveId, out var envelope, out var failureReason) || envelope is null)
		{
			UIRoot.Instance.ShowSuggestion(BuildLoadFailureText(saveId, failureReason));
			RefreshSlots();
			return;
		}

		if (SavePolicy.RequiresUpgrade(Game.ActiveModLoadout, envelope.Mods))
		{
			var target = GetAllSaveIds().FirstOrDefault(id => id.Kind == LocalSaveKind.Manual && !_saveStore.Exists(id));
			if (target == null)
			{
				UIRoot.Instance.ShowSuggestion(Game.Ui["save.upgrade_full"]);
				return;
			}
			var preview = SavePolicy.Prepare(Game.Session, Game.ActiveModLoadout, envelope.Mods, envelope.SaveGame);
			if (!await UIRoot.Instance.ShowConfirmAsync(Game.Ui["save.upgrade", saveId.Title, target.Title,
				preview.Changes.Count - 1], ConfirmDialogTone.Warning) || !current() ||
				!UIRoot.Instance.CanRestoreFocus(this) || revision != _saveStore.Revision(saveId)) return;
			_saveStore.WriteUpgrade(saveId, target, envelope);
			RefreshSlots();
			UIRoot.Instance.ShowToast(Game.Ui["save.upgraded", target.Title]);
			return;
		}
		if (!await SaveLoadWarningCoordinator.ConfirmAsync(envelope) || !current() || !UIRoot.Instance.CanRestoreFocus(this) ||
			revision != _saveStore.Revision(saveId))
		{
			return;
		}

		GameFlow.LoadSave(envelope.SaveGame);
		Game.Audio.PlaySfx("音效.装备");
		UIRoot.Instance.ShowToast(Game.Ui["code.saveslotselectionpanel_0015", saveId.Title]);
	}

	private async Task<bool> MayReplaceAsync(LocalSaveId id, bool deleting)
	{
		var revision = _saveStore.Revision(id);
		if (revision == null)
		{
			if (deleting) RefreshSlots();
			return !deleting;
		}
		var current = JianghuBook.Capture(this);
		var slot = _saveStore.GetSummary(id);
		bool readable = slot.CanLoad && _saveStore.TryLoad(id, out _, out _);
		if (!readable || !_skipConfirmationCheckBox.ButtonPressed)
		{
			var message = Game.Ui[deleting ? "save.delete" : "save.overwrite", id.Title];
			if (!readable) message = BuildLoadFailureText(id, slot.FailureReason) + "\n" + message;
			if (!await UIRoot.Instance.ShowConfirmAsync(message,
				readable ? ConfirmDialogTone.Warning : ConfirmDialogTone.Danger)) return false;
		}
		if (!current() || !UIRoot.Instance.CanRestoreFocus(this)) return false;
		if (revision == _saveStore.Revision(id)) return true;
		RefreshSlots();
		UIRoot.Instance.ShowSuggestion(Game.Ui["save.failed"]);
		return false;
	}

	private static string BuildLoadFailureText(LocalSaveId saveId, LocalSaveReadFailureReason failureReason) => failureReason switch
	{
		LocalSaveReadFailureReason.MissingFile => Game.Ui["save.missing", saveId.Title],
		LocalSaveReadFailureReason.EnvelopeVersionMismatch or LocalSaveReadFailureReason.SaveVersionMismatch
			=> Game.Ui["save.version", saveId.Title],
		LocalSaveReadFailureReason.InvalidFormat => Game.Ui["save.invalid", saveId.Title],
		LocalSaveReadFailureReason.PrimaryGameMismatch => Game.Ui["save.foreign"],
		_ => Game.Ui["save.unreadable", saveId.Title],
	};
}
