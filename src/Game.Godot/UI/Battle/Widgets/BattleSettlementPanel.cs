using Game.Application;
using Game.Application.Formatters;
using Game.Core.Model;
using Game.Core.Battle;
using Game.Godot.UI;
using Godot;

namespace Game.Godot.UI.Battle;

public partial class BattleSettlementPanel : JyPanel
{
	[Export]
	public PackedScene InventoryItemBoxScene { get; set; } = null!;

	[Export]
	public PackedScene SkillFragmentRewardBoxScene { get; set; } = null!;

	private readonly TaskCompletionSource _confirmationCompletion =
		new(TaskCreationOptions.RunContinuationsAsynchronously);

	private Label _titleLabel = null!;
	private Label _detailLabel = null!;
	private Label _rewardHeaderLabel = null!;
	private Label _countLabel = null!;
	private VirtualGrid _gridContainer = null!;
	private Label _emptyLabel = null!;
	private TextureButton _confirmButton = null!;
	private Label _confirmButtonLabel = null!;
	private BattleSettlementView? _view;
	private BattleStatistics? _statistics;
	private ScrollContainer? _results;
	private Button? _toggle;
	private IReadOnlyList<InfoRow>? _challenge;
	private InfoPanel? _progress;
	private Button? _progressButton;
	private ScrollContainer? _manifest;
	private Button? _list;
	private Game.StateOwner _owner;

	private bool Active => !_confirmationCompletion.Task.IsCompleted && _owner.IsAlive(this) &&
		IsVisibleInTree() && UIRoot.Instance.CanRestoreFocus(this);

	public override void _Ready()
	{
		base._Ready();
		GetNode<Label>("%EmptyLabel").Text = Game.Display.Ui("panel.empty_reward");
		_owner = Game.CaptureOwner();
		CloseButton.Hide();
		_titleLabel = GetNode<Label>("%TitleLabel");
		_detailLabel = GetNode<Label>("%DetailLabel");
		_rewardHeaderLabel = GetNode<Label>("%RewardHeaderLabel");
		_countLabel = GetNode<Label>("%CountLabel");
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_emptyLabel = GetNode<Label>("%EmptyLabel");
		_confirmButton = GetNode<TextureButton>("%ConfirmButton");
		_confirmButtonLabel = GetNode<Label>("%ConfirmButtonLabel");
		var root = _titleLabel.GetParent<Control>();
		var summary = new ScrollContainer { Name = "Summary", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
			FocusMode = FocusModeEnum.All };
		root.AddChild(summary);
		_detailLabel.Reparent(summary, false);
		_detailLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_detailLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		JianghuBook.Place(summary, 228, 197, 1464, 88);
		JianghuBook.Place(_titleLabel, 240, 115, 1440, 76);
		JianghuBook.LabelStyle(_titleLabel, true);
		foreach (var label in new[] { _rewardHeaderLabel, _detailLabel, _countLabel, _emptyLabel })
			JianghuBook.LabelStyle(label);
		JianghuBook.Place(_rewardHeaderLabel, 239, 305, 380, 57);
		JianghuBook.Place(_countLabel, 1470, 305, 210, 57);
		JianghuBook.Place(_gridContainer.GetParent<ScrollContainer>(), 270, 391, 1390, 414);
		_gridContainer.Columns = 7;
		JianghuBook.Place(_confirmButton, 810, 846, 300, 104);
		JianghuBook.Open(this, "settlement", Presentation.Reading.VisualArea.Item);
		var themes = UIRoot.Instance.Themes;
		themes.Identify(_detailLabel, "label", "settlement.detail");
		themes.Identify(_rewardHeaderLabel, "label", "settlement.rewards");
		JianghuTheme.InkAction(_confirmButton, 42, "settlement.confirm");
		_confirmButton.Pressed += Confirm;
		Refresh();
	}

	public void Configure(BattleSettlementView view, BattleStatistics? statistics = null,
		IReadOnlyList<InfoRow>? challenge = null)
	{
		ArgumentNullException.ThrowIfNull(view);
		_view = view;
		_statistics = statistics;
		_challenge = challenge;
		Refresh();
	}

	public override void HandleBack() => Confirm();

	public async Task AwaitConfirmationAsync(CancellationToken cancellationToken = default)
	{
		using var registration = cancellationToken.CanBeCanceled
			? cancellationToken.Register(() =>
			{
				if (_confirmationCompletion.TrySetCanceled(cancellationToken) && GodotObject.IsInstanceValid(this))
				{
					QueueFree();
				}
			})
			: default;

		await _confirmationCompletion.Task;
	}

	public override void _ExitTree()
	{
		base._ExitTree();
		_confirmationCompletion.TrySetCanceled();
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (Active && @event.IsActionPressed("ui_accept"))
		{
			Confirm();
			GetViewport().SetInputAsHandled();
		}
	}

	private void Confirm()
	{
		if (Active && _confirmationCompletion.TrySetResult())
		{
			QueueFree();
		}
	}

	private void Refresh()
	{
		if (!IsInsideTree() || _view is null)
		{
			return;
		}

		_titleLabel.Text = _view.Title;
		_detailLabel.Text = _view.Detail;
		_detailLabel.Visible = !string.IsNullOrWhiteSpace(_view.Detail);
		_rewardHeaderLabel.Text = _view.RewardHeader;
		_rewardHeaderLabel.Visible = !string.IsNullOrWhiteSpace(_view.RewardHeader);
		_countLabel.Text = Game.Display.Ui("battle.count", _view.RewardEntries.Count);
		_countLabel.Visible = _view.RewardEntries.Count > 0;
		_confirmButtonLabel.Text = _view.ConfirmText;
		FillRewardList(_view.RewardEntries);
		if (_view.RewardEntries.Count > 0 && _manifest == null)
			AddManifest(_view.RewardEntries);
		if (_statistics is { Policy.Show: true } snapshot && _toggle == null)
			AddStatistics(snapshot);
		if (_challenge is { Count: > 0 } rows && _progress == null)
		{
			var root = _titleLabel.GetParent<Control>();
			_progress = new InfoPanel { Position = new Vector2(222, 376), Size = new Vector2(1476, 465), Visible = false };
			root.AddChild(_progress);
			_progress.Bind(_ => rows);
			_progressButton = InfoPanel.Switch(root, Game.Display.Ui("battle.detail"), 1120, 293, () =>
			{
				if (Active) SelectPage(!_progress.Visible, false);
			});
			_progressButton.Name = "ChallengeSwitch";
			_progressButton.Size = new(240, 70);
			// Entry awards are committed by the story only after the terminal route.
			if (string.IsNullOrWhiteSpace(_view.RewardHeader)) SelectPage(true, false);
		}
	}

	// This list reads the actual grants already projected for this battle. No preview
	// or claim is issued by switching tabs, inspecting a row or repainting the page.
	private void AddManifest(IReadOnlyList<BattleSettlementRewardView> rewards)
	{
		var root = _titleLabel.GetParent<Control>();
		_manifest = new ScrollContainer
		{
			Name = "Manifest", Position = new(258, 382), Size = new(1404, 447), Visible = false,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FocusMode = FocusModeEnum.All
		};
		root.AddChild(_manifest);
		string Line(BattleSettlementRewardView item) => item switch
		{
			BattleSettlementSkillFragmentRewardView fragment => BattleSkillFragmentRewardBox.BuildDescription(fragment),
			BattleSettlementInventoryRewardView { Entry: StackInventoryEntry stack } => $"{item.DisplayName} × {stack.Quantity}",
			_ => item.DisplayName
		};
		var body = new Label
		{
			Name = "ManifestText", AutowrapMode = TextServer.AutowrapMode.WordSmart,
			SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore,
			Text = string.Join("\n", rewards.Select((item, i) => $"{i + 1:D2}　{Line(item)}"))
		};
		_manifest.AddChild(body);
		_list = InfoPanel.Switch(root, Game.Display.Ui("battle.loot_list"), 560, 293, () =>
		{
			if (Active) SelectPage(false, false, !_manifest.Visible);
		});
		_list.Name = "ListSwitch";
		_list.Size = new(240, 70);
	}

	// The toggle owns no battle, settlement service or confirm callback.
	private void AddStatistics(BattleStatistics snapshot)
	{
		var ranking = snapshot.Rank();
		var root = _titleLabel.GetParent();
		_toggle = new Button
		{
			Name = "StatisticsSwitch", Text = Game.Display.Ui("battle.statistics"), Position = new(840, 293), Size = new(240, 70)
		};
		_toggle.AddThemeFontSizeOverride("font_size", 30);
		root.AddChild(_toggle);
		_results = new ScrollContainer
		{
			Name = "Statistics", Position = new(247, 386), Size = new(1426, 450), Visible = false, FocusMode = FocusModeEnum.All
		};
		root.AddChild(_results);
		var table = new GridContainer { Columns = 7, SizeFlagsHorizontal = SizeFlags.ExpandFill };
		table.AddThemeConstantOverride("v_separation", 14);
		_results.AddChild(table);
		void Cell(string text, bool accent = false, bool name = false)
		{
			var label = new Label
			{
				Text = text, HorizontalAlignment = name ? HorizontalAlignment.Left : HorizontalAlignment.Right,
				CustomMinimumSize = new Vector2(name ? 290 : 145, 44),
				SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true, TooltipText = text,
				TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
			};
			if (accent) label.ThemeTypeVariation = JianghuTheme.Heading;
			label.AddThemeFontSizeOverride("font_size", 28);
			table.AddChild(label);
		}
		Cell(Game.Display.Ui("battle.fighter"), true, true);
		foreach (var title in new[] { Game.Display.Ui("battle.requested"), Game.Display.Ui("battle.actual"),
			Game.Display.Ui("battle.taken"), Game.Display.Ui("battle.healed"), Game.Display.Ui("battle.kills"), Game.Display.Ui("battle.score") }) Cell(title, true);
		foreach (var row in ranking.Rows)
		{
			bool best = ReferenceEquals(row, ranking.Best);
			var side = row.Participant.Team == snapshot.PlayerTeam ? Game.Display.Ui("battle.ally") : Game.Display.Ui("battle.enemy");
			Cell($"{(best ? Game.Display.Ui("battle.best") : side)}　{row.Participant.Name}", best, true);
			Cell(row.Requested.ToString(), best);
			Cell(row.Damage.ToString(), best);
			Cell(row.Taken.ToString(), best);
			Cell(row.Healing.ToString(), best);
			Cell(row.Kills.ToString(), best);
			Cell(row.Score.ToString("0.##"), best);
		}
		_toggle.Pressed += ToggleStatistics;
	}

	private void ToggleStatistics()
	{
		if (!Active || _results == null || _toggle == null) return;
		SelectPage(false, !_results.Visible);
	}

	private void SelectPage(bool challenge, bool statistics, bool manifest = false)
	{
		if (_manifest != null && _list != null)
		{
			_manifest.Visible = manifest;
			_list.Text = Game.Display.Ui(manifest ? "battle.back_result" : "battle.loot_list");
		}
		bool hasLoot = !string.IsNullOrWhiteSpace(_view?.RewardHeader);
		if (!hasLoot && _progress != null && !statistics) challenge = true;
		if (_progress != null && _progressButton != null)
		{
			_progress.Visible = challenge;
			_progressButton.Text = challenge && hasLoot ? Game.Display.Ui("battle.back_result") : Game.Display.Ui("battle.detail");
			_progressButton.Disabled = challenge && !hasLoot;
		}
		if (_results != null && _toggle != null)
		{
			_results.Visible = statistics;
			_toggle.Text = statistics ? (!hasLoot && _progress != null ? Game.Display.Ui("battle.back_detail") : Game.Display.Ui("battle.back_result")) : Game.Display.Ui("battle.statistics");
		}
		bool rewards = !challenge && !statistics;
		_gridContainer.GetParent<ScrollContainer>().Visible = rewards && !manifest;
		_rewardHeaderLabel.Visible = rewards && !string.IsNullOrWhiteSpace(_view?.RewardHeader);
		_countLabel.Visible = rewards && _view?.RewardEntries.Count > 0;
		_emptyLabel.Visible = _rewardHeaderLabel.Visible && !_countLabel.Visible;
	}

	private void FillRewardList(IReadOnlyList<BattleSettlementRewardView> rewardEntries)
	{
		_emptyLabel.Visible = rewardEntries.Count == 0
			&& !string.IsNullOrWhiteSpace(_view?.RewardHeader);

		_gridContainer.SetItems(rewardEntries, CreateRewardControl, (control, reward, _) =>
		{
			switch (reward)
			{
				case BattleSettlementInventoryRewardView inventoryReward:
					((InventoryItemBox)control).Setup(inventoryReward.Entry);
					break;
				case BattleSettlementSkillFragmentRewardView fragmentReward:
					((BattleSkillFragmentRewardBox)control).Setup(fragmentReward);
					break;
			}
		}, reward => reward.GetType().FullName!);
	}

	private Control CreateRewardControl(BattleSettlementRewardView reward)
	{
		return reward switch
		{
			BattleSettlementInventoryRewardView => CreateItemBox(),
			BattleSettlementSkillFragmentRewardView => CreateSkillFragmentBox(),
			_ => throw new NotSupportedException($"Unsupported settlement reward view '{reward.GetType().Name}'."),
		};
	}

	private InventoryItemBox CreateItemBox()
	{
		if (InventoryItemBoxScene is null)
		{
			throw new InvalidOperationException("InventoryItemBoxScene is not assigned.");
		}

		var instance = InventoryItemBoxScene.Instantiate();
		if (instance is not InventoryItemBox itemBox)
		{
			instance.QueueFree();
			throw new InvalidOperationException("InventoryItemBox scene root must be InventoryItemBox.");
		}

		itemBox.EntrySelected += OnRewardEntrySelected;
		return itemBox;
	}

	private BattleSkillFragmentRewardBox CreateSkillFragmentBox()
	{
		if (SkillFragmentRewardBoxScene is null)
		{
			throw new InvalidOperationException("SkillFragmentRewardBoxScene is not assigned.");
		}

		var instance = SkillFragmentRewardBoxScene.Instantiate();
		if (instance is not BattleSkillFragmentRewardBox rewardBox)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Skill fragment reward box scene root must be BattleSkillFragmentRewardBox.");
		}

		return rewardBox;
	}

	private void OnRewardEntrySelected(InventoryEntry entry)
	{
		if (Active) UIRoot.Instance.ShowInventoryEntryDetailPanel(entry);
	}

}
