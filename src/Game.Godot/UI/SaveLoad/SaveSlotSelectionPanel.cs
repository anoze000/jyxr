using Game.Application;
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

		ApplyModeText();
		if (_mode != SaveSlotPanelMode.Save)
			_slotText.TextChanged += _ => ApplyFilter(resetScroll: true);
		RefreshSlots();
	}

	private void ApplyModeText()
	{
		_slotText.PlaceholderText = _mode == SaveSlotPanelMode.Save
			? $"存档备注（选填，最多 {SaveMetadata.MaxNoteLength} 个字）"
			: "搜索备注、队长或地图";
		switch (_mode)
		{
			case SaveSlotPanelMode.Save:
				_titleLabel.Text = "选择存档位置";
				_subtitleLabel.Text = "选择槽位保存。备注留空时会清除原备注。";
				_skipConfirmationCheckBox.Show();
				return;
			case SaveSlotPanelMode.Load:
				_titleLabel.Text = "选择读档位置";
				_subtitleLabel.Text = "选择存档继续游戏。";
				_skipConfirmationCheckBox.Hide();
				return;
			case SaveSlotPanelMode.Delete:
				_titleLabel.Text = "选择删除存档";
				_subtitleLabel.Text = "选择存档删除其数据。";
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
			card.Pressed += () => OnSaveCardPressed(card.SaveId);
			return card;
		}

		instance.QueueFree();
		throw new InvalidOperationException("Save slot card scene root must be SaveSlotCard.");
	}

	private async void OnSaveCardPressed(LocalSaveId saveId)
	{
		if (_busy || !_owner.IsAlive(this)) return;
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
			UIRoot.Instance.ShowSuggestion(exception.Message);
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
		catch (ArgumentException error)
		{
			UIRoot.Instance.ShowSuggestion(error.Message);
			_slotText.GrabFocus();
			return;
		}
		if (_saveStore.Exists(saveId) && !ShouldSkipConfirmation())
		{
			var confirmed = await UIRoot.Instance.ShowConfirmAsync($"{saveId.Title}已有进度，确认覆盖吗？");
			if (!confirmed)
			{
				return;
			}
		}

		if (!_owner.IsAlive(this)) return;
		_saveStore.SaveCurrentSession(saveId, note);
		if (!_owner.IsAlive(this)) return;
		Game.Audio.PlaySfx("音效.装备");
		UIRoot.Instance.ShowToast($"已写入{saveId.Title}");
		UIRoot.Instance.CloseMainPanel();
	}

	private async Task DeleteAsync(LocalSaveId saveId)
	{
		if (!_saveStore.Exists(saveId))
		{
			RefreshSlots();
			return;
		}

		if (!ShouldSkipConfirmation())
		{
			var confirmed = await UIRoot.Instance.ShowConfirmAsync($"确认删除{saveId.Title}吗？");
			if (!confirmed)
			{
				return;
			}
		}

		if (!_owner.IsAlive(this)) return;
		if (!_saveStore.Delete(saveId))
		{
			UIRoot.Instance.ShowSuggestion($"{saveId.Title}不存在。");
			RefreshSlots();
			return;
		}

		UIRoot.Instance.ShowToast($"已删除{saveId.Title}");
		Game.Audio.PlaySfx("音效.装备");
		RefreshSlots();
	}

	private async Task LoadAsync(LocalSaveId saveId)
	{
		if (!_saveStore.TryLoad(saveId, out var envelope, out var failureReason) || envelope is null)
		{
			UIRoot.Instance.ShowSuggestion(BuildLoadFailureText(saveId, failureReason));
			RefreshSlots();
			return;
		}

		if (!await SaveLoadWarningCoordinator.ConfirmAsync(envelope) || !_owner.IsAlive(this))
		{
			return;
		}

		GameFlow.LoadSave(envelope.SaveGame);
		Game.Audio.PlaySfx("音效.装备");
		CompleteLoad($"已读取{saveId.Title}");
	}

	private void CompleteLoad(string toastText)
	{
		UIRoot.Instance.ShowToast(toastText);
	}

	private bool ShouldSkipConfirmation() => _skipConfirmationCheckBox.ButtonPressed;

	private static string BuildLoadFailureText(LocalSaveId saveId, LocalSaveReadFailureReason failureReason) => failureReason switch
	{
		LocalSaveReadFailureReason.MissingFile => $"{saveId.Title}不存在。",
		LocalSaveReadFailureReason.EnvelopeVersionMismatch or LocalSaveReadFailureReason.SaveVersionMismatch
			=> $"{saveId.Title}版本不兼容，无法读取。",
		LocalSaveReadFailureReason.InvalidFormat => $"{saveId.Title}解析失败，无法读取。",
		_ => $"{saveId.Title}无法读取。",
	};
}
