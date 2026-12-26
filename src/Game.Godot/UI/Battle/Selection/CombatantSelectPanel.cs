using Game.Application;
using Game.Core.Definitions;
using Godot;
using GameRoot = Game.Godot.Game;

namespace Game.Godot.UI;

public partial class CombatantSelectPanel : JyPanel
{
	[Export]
	public PackedScene CharacterCardScene { get; set; } = null!;

	[Export]
	public string PreviewBattleId { get; set; } = string.Empty;

	private VirtualGrid _gridContainer = null!;
	private Label _titleLabel = null!;
	private Label _capacityLabel = null!;
	private Label _selectedCountLabel = null!;
	private Label _warningLabel = null!;
	private TextureButton _confirmButton = null!;
	private Label _confirmButtonLabel = null!;

	private readonly HashSet<string> _requiredIds = new(StringComparer.Ordinal);
	private readonly HashSet<string> _forbiddenIds = new(StringComparer.Ordinal);
	private readonly HashSet<string> _selectedIds = new(StringComparer.Ordinal);
	private string _battleId = string.Empty;
	private BattleDefinition? _field;
	private string _battleName = string.Empty;
	private int _deploySlotCount;
	private bool _isConfigured;
	private BattleDeploymentPlan? _deployment;
	internal bool WasCancelled { get; private set; }
	private readonly TaskCompletionSource<IReadOnlyList<string>> _deploymentCompletion =
		new(TaskCreationOptions.RunContinuationsAsynchronously);

	public IReadOnlyList<string> SelectedCharacterIds => GetSelectedCharacterIds();

	public override void _Ready()
	{
		base._Ready();
		GetNode<Label>("%ConfirmButtonLabel").Text = GameRoot.Display.Ui("panel.deploy");
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_titleLabel = GetNode<Label>("%TitleLabel");
		_capacityLabel = GetNode<Label>("%CapacityLabel");
		_selectedCountLabel = GetNode<Label>("%SelectedCountLabel");
		_warningLabel = GetNode<Label>("%WarningLabel");
		_confirmButton = GetNode<TextureButton>("%ConfirmButton");
		_confirmButtonLabel = GetNode<Label>("%ConfirmButtonLabel");
		JianghuBook.LabelStyle(_titleLabel, true);
		JianghuBook.Place(_titleLabel, 207, 134, 1200, 70);
		_titleLabel.ClipText = true;
		_titleLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		JianghuBook.Place(_gridContainer.GetParent<Control>(), 211, 227, 1190, 671);
		foreach (var label in new[] { _capacityLabel, _selectedCountLabel, _warningLabel })
		{
			JianghuBook.LabelStyle(label);
			label.AddThemeFontSizeOverride("font_size", label == _warningLabel ? 24 : 31);
			label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			label.HorizontalAlignment = HorizontalAlignment.Center;
			label.Size = new(272, label.Size.Y);
			label.Position = new(0, label.Position.Y);
		}
		_warningLabel.ThemeTypeVariation = JianghuTheme.Heading;
		JianghuBook.Open(this, "deployment", Presentation.Reading.VisualArea.Character, 1432);
		Game.OnLanguageChanged(this, () =>
		{
			_confirmButtonLabel.Text = GameRoot.Display.Ui("panel.deploy");
			if (_field != null) _battleName = Game.Display.Name(_field);
			Refresh();
		});
		_confirmButton.Pressed += ConfirmSelection;
		ClosePanelRequested += () =>
		{
			if (_deployment != null && !_deploymentCompletion.Task.IsCompleted)
			{
				WasCancelled = true;
				_deploymentCompletion.TrySetResult([]);
			}
		};

		if (!string.IsNullOrWhiteSpace(PreviewBattleId))
		{
			Configure(PreviewBattleId);
			return;
		}

		Refresh();
	}

	public void Configure(string battleId)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(battleId);
		Configure(Game.ContentRepository.GetBattle(battleId));
	}

	public void Configure(BattleDefinition battle) => Configure(battle, EmptyForbiddenSet);

	internal void ConfigureDeployment(BattleDefinition battle, BattleDeploymentPlan deployment)
	{
		_deployment = deployment;
		CloseButton.Visible = true;
		_field = battle;
		_battleId = battle.Id;
		_battleName = string.IsNullOrWhiteSpace(battle.Name) ? battle.Id : Game.Display.Name(battle);
		_deploySlotCount = deployment.Maximum;
		_requiredIds.UnionWith(deployment.Required);
		_forbiddenIds.UnionWith(deployment.Forbidden);
		_selectedIds.UnionWith(deployment.Required);
		_isConfigured = true;
		Refresh();
	}

	public void Configure(BattleDefinition battle, IReadOnlySet<string> forbiddenCharacterIds)
	{
		ArgumentNullException.ThrowIfNull(battle);
		ArgumentNullException.ThrowIfNull(forbiddenCharacterIds);

		_field = battle;
		_battleId = battle.Id;
		_battleName = string.IsNullOrWhiteSpace(battle.Name) ? battle.Id : Game.Display.Name(battle);
		_deploySlotCount = CountPlayerDeploySlots(battle);
		_requiredIds.Clear();
		_forbiddenIds.Clear();
		_selectedIds.Clear();
		foreach (var forbiddenId in forbiddenCharacterIds)
		{
			if (!string.IsNullOrWhiteSpace(forbiddenId))
			{
				_forbiddenIds.Add(forbiddenId);
			}
		}

		foreach (var characterId in battle.RequiredCharacterIds)
		{
			if (string.IsNullOrWhiteSpace(characterId))
			{
				continue;
			}

			if (!Game.State.Party.ContainsMember(characterId))
			{
				continue;
			}

			_requiredIds.Add(characterId);
			_selectedIds.Add(characterId);
		}

		_isConfigured = true;
		Refresh();
	}

	public async Task<IReadOnlyList<string>> AwaitDeploymentAsync(CancellationToken cancellationToken = default)
	{
		using var registration = cancellationToken.CanBeCanceled
			? cancellationToken.Register(() =>
			{
				if (_deploymentCompletion.TrySetCanceled(cancellationToken) && GodotObject.IsInstanceValid(this))
				{
					QueueFree();
				}
			})
			: default;

		return await _deploymentCompletion.Task;
	}

	public override void _ExitTree()
	{
		base._ExitTree();
		if (!_deploymentCompletion.Task.IsCompleted)
		{
			_deploymentCompletion.TrySetCanceled();
		}
	}

	private void Refresh()
	{
		if (!IsInsideTree() || !_isConfigured)
		{
			return;
		}

		_titleLabel.Text = string.IsNullOrWhiteSpace(_battleName)
			? GameRoot.Display.Ui("battle.choose")
			: GameRoot.Display.Ui("battle.choose_for", _battleName);

		_titleLabel.TooltipText = _titleLabel.Text;
		var members = _deployment?.Members ?? Game.State.Party.Members;
		_gridContainer.SetItems(members, CreateCard, (card, member, _) =>
		{
			var isRequired = _requiredIds.Contains(member.Id);
			card.Setup(member, _selectedIds.Contains(member.Id), isRequired,
				_forbiddenIds.Contains(member.Id) && !isRequired);
			if (_deployment != null && _forbiddenIds.Contains(member.Id))
				card.TooltipText = GameRoot.Display.Ui("battle.not_selectable");
		});

		RefreshFooter();
	}

	private CombatantSelectCard CreateCard()
	{
		if (CharacterCardScene is null)
		{
			throw new InvalidOperationException("Combatant select card scene is not assigned.");
		}

		var instance = CharacterCardScene.Instantiate();
		if (instance is not CombatantSelectCard card)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Combatant select card scene root must be CombatantSelectCard.");
		}

		card.SelectionRequested += ToggleSelection;
		return card;
	}

	private void ToggleSelection(string characterId)
	{
		if (_requiredIds.Contains(characterId))
		{
			return;
		}

		if (_forbiddenIds.Contains(characterId))
		{
			RefreshFooter(GameRoot.Display.Ui("battle.repeat_error"));
			return;
		}

		if (_selectedIds.Remove(characterId))
		{
			_gridContainer.RefreshItems();
			RefreshFooter();
			return;
		}

		if (_selectedIds.Count >= _deploySlotCount)
		{
			RefreshFooter(GameRoot.Display.Ui("battle.full"));
			return;
		}

		_selectedIds.Add(characterId);
		_gridContainer.RefreshItems();
		RefreshFooter();
	}

	private void ConfirmSelection()
	{
		var validationMessage = GetValidationMessage();
		if (!string.IsNullOrEmpty(validationMessage))
		{
			RefreshFooter(validationMessage);
			return;
		}

		var selected = GetSelectedCharacterIds();
		Game.Logger.Info($"Battle deployment selected for '{_battleId}': {string.Join(", ", selected)}");
		if (_deploymentCompletion.TrySetResult(selected))
		{
			QueueFree();
		}
	}

	private void RefreshFooter(string? transientWarning = null)
	{
		_capacityLabel.Text = _deployment == null ? GameRoot.Display.Ui("battle.capacity", _deploySlotCount)
			: GameRoot.Display.Ui("battle.limits", _deployment.Minimum, _deployment.Maximum);
		_selectedCountLabel.Text = GameRoot.Display.Ui("battle.chosen", _selectedIds.Count);

		var warning = transientWarning ?? GetValidationMessage();
		_warningLabel.Text = warning;
		_warningLabel.Visible = !string.IsNullOrWhiteSpace(warning);

		var canConfirm = string.IsNullOrEmpty(GetValidationMessage());
		_confirmButton.Disabled = !canConfirm;
		_confirmButton.Modulate = canConfirm ? Colors.White : new Color(0.55f, 0.55f, 0.55f, 0.8f);
		_confirmButtonLabel.Modulate = canConfirm ? Colors.White : new Color(0.75f, 0.75f, 0.75f, 1f);
	}

	private string GetValidationMessage()
	{
		if (_deployment != null) return _deployment.Validate(GetSelectedCharacterIds()) ?? string.Empty;

		if (_deploySlotCount <= 0)
		{
			return GameRoot.Display.Ui("battle.no_slot");
		}

		if (_requiredIds.Count > _deploySlotCount)
		{
			return GameRoot.Display.Ui("battle.too_many_required");
		}

		if (_selectedIds.Count == 0)
		{
			return GameRoot.Display.Ui("battle.at_least_one");
		}

		if (_selectedIds.Any(selectedId => _forbiddenIds.Contains(selectedId) && !_requiredIds.Contains(selectedId)))
		{
			return GameRoot.Display.Ui("battle.forbidden");
		}

		if (_selectedIds.Count > _deploySlotCount)
		{
			return GameRoot.Display.Ui("battle.too_many");
		}

		return string.Empty;
	}

	private string[] GetSelectedCharacterIds() =>
		(_deployment?.Members ?? Game.State.Party.Members)
			.Where(member => _selectedIds.Contains(member.Id))
			.Select(member => member.Id)
			.ToArray();

	internal static int CountPlayerDeploySlots(BattleDefinition battle) =>
		battle.Participants.Count(participant =>
			participant.Team == GameRoot.Config.BattlePlayerTeam &&
			participant.PartyIndex is not null &&
			participant.CharacterId is null);

	private static IReadOnlySet<string> EmptyForbiddenSet { get; } = new HashSet<string>(StringComparer.Ordinal);
}
