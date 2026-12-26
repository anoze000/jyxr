using Game.Core.Model;
using Godot;

namespace Game.Godot.UI.Battle;

public partial class BattleItemPanel : JyPanel
{
	[Export]
	public PackedScene InventoryItemBoxScene { get; set; } = null!;

	private readonly TaskCompletionSource<InventoryEntry?> _selectionCompletion =
		new(TaskCreationOptions.RunContinuationsAsynchronously);

	private VirtualGrid _gridContainer = null!;
	private Label _countLabel = null!;
	private Label _emptyLabel = null!;
	private Func<InventoryEntry, bool>? _hasTarget;
	private IReadOnlyList<InventoryEntry> _entries = [];

	public override void _Ready()
	{
		base._Ready();
		var title = GetNode<Label>("ContentRoot/TitleLabel");
		var hint = GetNode<Label>("ContentRoot/HintLabel");
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_countLabel = GetNode<Label>("%CountLabel");
		_emptyLabel = GetNode<Label>("%EmptyLabel");
		JianghuBook.LabelStyle(title, true);
		JianghuBook.LabelStyle(hint);
		JianghuBook.LabelStyle(_emptyLabel);
		JianghuBook.LabelStyle(_countLabel);
		JianghuBook.Place(title, 706, 134, 508, 66);
		JianghuBook.Place(hint, 242, 208, 1396, 56);
		JianghuBook.Place(_countLabel, 228, 146, 280, 48);
		JianghuBook.Place(_gridContainer.GetParent<Control>(), 372, 288, 1220, 637);
		JianghuBook.Open(this, "battle-item", Presentation.Reading.VisualArea.Item);
		ClosePanelRequested += () => _selectionCompletion.TrySetResult(null);
		void Translate()
		{
			title.Text = Game.Display.Ui("panel.items");
			hint.Text = Game.Display.Ui("panel.item_hint");
			_emptyLabel.Text = Game.Display.Ui("battle.no_item");
			Refresh();
		}
		Translate();
		Game.OnLanguageChanged(this, Translate);
	}

	public void Configure(IReadOnlyList<InventoryEntry> entries, Func<InventoryEntry, bool>? hasTarget = null)
	{
		ArgumentNullException.ThrowIfNull(entries);
		_entries = entries;
		_hasTarget = hasTarget;
		Refresh();
	}

	public async Task<InventoryEntry?> AwaitSelectionAsync(CancellationToken cancellationToken = default)
	{
		using var registration = cancellationToken.CanBeCanceled
			? cancellationToken.Register(() =>
			{
				if (_selectionCompletion.TrySetCanceled(cancellationToken) && GodotObject.IsInstanceValid(this))
				{
					QueueFree();
				}
			})
			: default;

		return await _selectionCompletion.Task;
	}

	public override void _ExitTree()
	{
		base._ExitTree();
		if (!_selectionCompletion.Task.IsCompleted)
		{
			_selectionCompletion.TrySetResult(null);
		}
	}

	private void Refresh()
	{
		if (!IsInsideTree())
		{
			return;
		}

		_countLabel.Text = Game.Display.Ui("battle.count", _entries.Count);
		_emptyLabel.Visible = _entries.Count == 0;

		_gridContainer.SetItems(_entries, CreateItemBox, (box, entry, _) =>
		{
			box.Setup(entry);
			box.Modulate = HasTarget(entry) ? Colors.White : new Color(.62f, .62f, .62f);
		});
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

		itemBox.EntrySelected += OnEntrySelected;
		return itemBox;
	}

	private bool HasTarget(InventoryEntry entry) => Game.State.Inventory.ContainsEntry(entry) &&
		(_hasTarget?.Invoke(entry) ?? true);

	private void OnEntrySelected(InventoryEntry entry)
	{
		var revision = entry.Revision;
		var owner = Game.CaptureOwner();
		var action = new DetailPanelAction(
			Game.Display.Ui("battle.use"),
			IsEnabled: HasTarget(entry),
			() =>
			{
				if (owner.IsAlive(this) && IsVisibleInTree() && !_selectionCompletion.Task.IsCompleted &&
					entry.Revision == revision && _entries.Contains(entry) && HasTarget(entry))
					CompleteSelection(entry);
				else if (owner.IsAlive(this)) UIRoot.Instance.ShowSuggestion(Game.Ui["book.stale"]);
				return Task.CompletedTask;
			}, DisabledReason: Game.Display.Ui("battle.error.invalid_item_target"));
		UIRoot.Instance.ShowInventoryEntryDetailPanel(entry, action);
	}

	private void CompleteSelection(InventoryEntry entry)
	{
		if (_selectionCompletion.TrySetResult(entry))
		{
			QueueFree();
		}
	}

}
