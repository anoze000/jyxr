using Game.Application;
using Game.Application.Mods;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Godot.Resources;
using Game.Godot.Persistence;
using Godot;

namespace Game.Godot.UI;

public partial class SaveSlotCard : Button
{
	public LocalSaveId SaveId { get; private set; } = LocalSaveId.Auto;

	private Label _titleLabel = null!;
	private Label _noteLabel = null!;
	private Label _nameLabel = null!;
	private Label _partyCountLabel = null!;
	private Label _playTimeLabel = null!;
	private Label _gameTimeLabel = null!;
	private Label _difficultyLabel = null!;
	private Label _roundLabel = null!;
	private Label _locationLabel = null!;
	private Label _savedAtLabel = null!;
	private TextureRect _portrait = null!;
	private Control _latestBadge = null!;
	private Control _noRegretBadge = null!;
	private Control _structuralRiskBadge = null!;
	private Control _gameplayRiskBadge = null!;

	public override void _Ready()
	{
		_titleLabel = GetNode<Label>("%TitleLabel");
		_noteLabel = GetNode<Label>("%NoteLabel");
		_nameLabel = GetNode<Label>("%NameLabel");
		_partyCountLabel = GetNode<Label>("%PartyCountLabel");
		_playTimeLabel = GetNode<Label>("%PlayTimeLabel");
		_gameTimeLabel = GetNode<Label>("%GameTimeLabel");
		_difficultyLabel = GetNode<Label>("%DifficultyLabel");
		_roundLabel = GetNode<Label>("%RoundLabel");
		_locationLabel = GetNode<Label>("%LocationLabel");
		_savedAtLabel = GetNode<Label>("%SavedAtLabel");
		_portrait = GetNode<TextureRect>("%Portrait");
		_latestBadge = GetNode<Control>("%LatestBadge");
		_noRegretBadge = GetNode<Control>("%NoRegretBadge");
		_structuralRiskBadge = GetNode<Control>("%StructuralRiskBadge");
		_gameplayRiskBadge = GetNode<Control>("%GameplayRiskBadge");
		GetNode<VBoxContainer>("VBox").AddThemeConstantOverride("separation", 2);
		AddThemeStyleboxOverride("focus", JianghuTheme.Flat(Colors.Transparent, new Color("9E3824"), 4, 0));
		foreach (var label in FindChildren("*", "Label", true, false).OfType<Label>())
			label.AddThemeConstantOverride("line_spacing", 0);
	}

	private void Localize()
	{
		_latestBadge.GetNode<Label>("Label").Text = Game.Ui["ui.save_slot_card.text_0002"];
		_noRegretBadge.GetNode<Label>("Label").Text = Game.Ui["ui.save_slot_card.text_0003"];
		_structuralRiskBadge.GetNode<Label>("Label").Text = Game.Ui["ui.save_slot_card.text_0004"];
		_gameplayRiskBadge.GetNode<Label>("Label").Text = Game.Ui["ui.save_slot_card.text_0005"];
		_structuralRiskBadge.TooltipText = Game.Ui["ui.save_slot_card.tooltip_text_0001"];
		_gameplayRiskBadge.TooltipText = Game.Ui["ui.save_slot_card.tooltip_text_0002"];
	}

	public void Configure(
		LocalSaveSummary summary,
		SaveSlotPanelMode mode,
		bool isMostRecentNonAuto,
		string mapName)
	{
		Localize();
		SaveId = summary.SaveId;
		Disabled = mode switch
		{
			SaveSlotPanelMode.Save => false,
			SaveSlotPanelMode.Load => !summary.CanLoad,
			SaveSlotPanelMode.Delete => !summary.HasSave,
			_ => throw new InvalidOperationException($"Unsupported save slot panel mode: {mode}"),
		};
		Modulate = Disabled
			? new Color(1f, 1f, 1f, summary.HasSave ? .94f : .71f)
			: Colors.White;
		_titleLabel.Text = summary.SaveId.Title;
		_noteLabel.Text = summary.CanLoad ? summary.Note ?? string.Empty : string.Empty;
		TooltipText = _noteLabel.Text;
		FocusMode = Disabled ? FocusModeEnum.None : FocusModeEnum.All;
		_latestBadge.Visible = summary.CanLoad && isMostRecentNonAuto;
		_noRegretBadge.Visible = summary.CanLoad && summary.NoRegret;
		_structuralRiskBadge.Visible = summary.CanLoad && summary.ModWarningImpact == SaveImpact.Structural;
		_gameplayRiskBadge.Visible = summary.CanLoad && summary.ModWarningImpact == SaveImpact.Gameplay;

		if (!summary.HasSave)
		{
			_portrait.Texture = null;
			_nameLabel.Text = Game.Ui["code.saveslotcard_0001"];
			_partyCountLabel.Text = string.Empty;
			_playTimeLabel.Text = string.Empty;
			_gameTimeLabel.Text = string.Empty;
			_difficultyLabel.Text = string.Empty;
			_roundLabel.Text = string.Empty;
			_locationLabel.Text = string.Empty;
			_savedAtLabel.Text = string.Empty;
			return;
		}

		if (!summary.CanLoad)
		{
			_portrait.Texture = null;
			_nameLabel.Text = BuildInvalidSlotTitle(summary.FailureReason);
			_partyCountLabel.Text = string.Empty;
			_playTimeLabel.Text = string.Empty;
			_gameTimeLabel.Text = string.Empty;
			_difficultyLabel.Text = string.Empty;
			_roundLabel.Text = string.Empty;
			_locationLabel.Text = string.Empty;
			_savedAtLabel.Text = string.Empty;
			return;
		}

		_portrait.Texture = AssetResolver.LoadTexture(summary.LeaderPortrait);
		_nameLabel.Text = summary.LeaderName ?? Game.Ui["code.saveslotcard_0002"];
		_partyCountLabel.Text = Game.Ui["code.saveslotcard_0003", summary.PartyMemberCount];
		_playTimeLabel.Text = Game.Ui["code.saveslotcard_0004", FormatDuration(summary.PlayTimeSeconds)];
		_gameTimeLabel.Text = BuildGameTimeText(summary.Clock);
		_difficultyLabel.Text = summary.Difficulty switch
		{
			GameDifficulty.Normal => Game.Ui["save.normal"],
			GameDifficulty.Hard => Game.Ui["save.hard"],
			GameDifficulty.Crazy => Game.Ui["save.crazy"],
			_ => GameDifficultyFormatter.FormatNameCn(summary.Difficulty)
		};
		_roundLabel.Text = Game.Ui["code.saveslotcard_0005", summary.Round];
		_locationLabel.Text = Game.Ui["code.saveslotcard_0006", mapName];
		TooltipText = string.Join("\n", new[] { SaveId.Title, _noteLabel.Text, _nameLabel.Text, _locationLabel.Text }
			.Where(value => value.Length != 0));
		_savedAtLabel.Text = summary.SavedAtUtc is null
			? string.Empty
			: Game.Ui["code.saveslotcard_0007", summary.SavedAtUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")];
	}

	private static string FormatDuration(long seconds)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(seconds);
		long minutes = seconds / 60;
		return minutes < 60 ? Game.Ui["save.minutes", minutes] : Game.Ui["save.hours", minutes / 60, minutes % 60];
	}

	private static string BuildGameTimeText(ClockRecord? clockRecord)
	{
		if (clockRecord is null)
		{
			return string.Empty;
		}

		var clock = ClockState.Restore(clockRecord);
		if (Game.Ui.Language == "en") return Game.Ui["save.clock", clock.Year, clock.Month, clock.Day, clock.TimeSlot];
		return Game.Ui["save.clock", ClockFormatter.FormatPositiveInteger(clock.Year, Game.Display),
			ClockFormatter.FormatPositiveIntegerCn(clock.Month), ClockFormatter.FormatPositiveIntegerCn(clock.Day),
			clock.TimeSlot.ToChineseBranch()];
	}

	internal static string ResolveMapName(string? mapId)
	{
		if (string.IsNullOrWhiteSpace(mapId))
		{
			return Game.Ui["save.no_map"];
		}

		if (Game.ContentRepository.TryGetMap(mapId, out var map))
		{
			return Game.Display.Name(map);
		}

		Game.Logger.Warning($"Save slot map definition is missing: {mapId}");
		return mapId;
	}

	private static string BuildInvalidSlotTitle(LocalSaveReadFailureReason failureReason) => failureReason switch
	{
		LocalSaveReadFailureReason.EnvelopeVersionMismatch or LocalSaveReadFailureReason.SaveVersionMismatch
			=> Game.Ui["save.bad_version"],
		LocalSaveReadFailureReason.InvalidFormat => Game.Ui["save.corrupt"],
		LocalSaveReadFailureReason.PrimaryGameMismatch => Game.Ui["save.foreign"],
		LocalSaveReadFailureReason.MissingFile => Game.Ui["code.saveslotcard_0001"],
		_ => Game.Ui["save.bad"],
	};
}
