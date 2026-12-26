using Game.Application;
using Game.Application.Formatters;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;
using Godot;

namespace Game.Godot.UI;

public partial class ItemTargetSelectionPanel : JyPanel
{
	[Export]
	public PackedScene TargetCharacterBoxScene { get; set; } = null!;

	private VirtualGrid _gridContainer = null!;
	private Label _itemLabel = null!;
	private Label _hintLabel = null!;
	private SpinBox _quantityInput = null!;
	private InventoryEntry? _entry;
	private IDisposable? _saveLoadedSubscription;
	private bool _isUsing;
	private int _generation;
	private long _revision;

	public override void _Ready()
	{
		base._Ready();
		GetNode<Label>("ContentRoot/TitleLabel").Text = Game.Display.Ui("panel.target");
		GetNode<Label>("ContentRoot/ItemUseRow/QuantityLabel").Text = Game.Display.Ui("panel.amount");
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_itemLabel = GetNode<Label>("%ItemLabel");
		_hintLabel = GetNode<Label>("%HintLabel");
		_quantityInput = GetNode<SpinBox>("%QuantityInput");
		var title = GetNode<Label>("ContentRoot/TitleLabel");
		JianghuBook.LabelStyle(title, true);
		JianghuBook.LabelStyle(_itemLabel);
		JianghuBook.LabelStyle(_hintLabel);
		JianghuBook.LabelStyle(GetNode<Label>("ContentRoot/ItemUseRow/QuantityLabel"));
		_itemLabel.ClipText = true;
		_itemLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		_itemLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		JianghuBook.Place(title, 670, 133, 580, 70);
		JianghuBook.Place(GetNode<Control>("ContentRoot/ItemUseRow"), 423, 212, 1050, 62);
		JianghuBook.Place(_gridContainer.GetParent<ScrollContainer>(), 254, 301, 1392, 534);
		JianghuBook.Place(_hintLabel, 230, 854, 1460, 83);
		JianghuBook.Open(this, "recipient", Presentation.Reading.VisualArea.Item);
		Game.OnLanguageChanged(this, () =>
		{
			title.Text = Game.Display.Ui("panel.target");
			GetNode<Label>("ContentRoot/ItemUseRow/QuantityLabel").Text = Game.Display.Ui("panel.amount");
			var quantity = _quantityInput.Value;
			Refresh();
			_quantityInput.Value = quantity;
		});
		_saveLoadedSubscription = Game.Session.Events.Subscribe<SaveLoadedEvent>(_ => QueueFree());
		Refresh();
	}

	public override void _ExitTree()
	{
		_saveLoadedSubscription?.Dispose();
		_saveLoadedSubscription = null;
		base._ExitTree();
	}

	public void Configure(InventoryEntry entry)
	{
		ArgumentNullException.ThrowIfNull(entry);
		_generation++;
		_revision = entry.Revision;
		_entry = entry;
		Refresh();
	}

	private void Refresh()
	{
		if (!IsInsideTree() || _entry is null)
		{
			return;
		}

		var analysis = Game.ItemUseService.Analyze(_entry);
		_itemLabel.Text = Game.Display.Name(_entry.Definition) +
			(_entry is EquipmentInstanceInventoryEntry ? $"   ◇ {_entry.EntryNumber}" : "");
		_itemLabel.TooltipText = _itemLabel.Text;
		_hintLabel.Text = analysis.Message;
		var maxQuantity = Game.ItemUseService.GetMaxUseQuantity(_entry);
		_quantityInput.MaxValue = Math.Max(1, maxQuantity);
		_quantityInput.Value = 1;
		_quantityInput.Editable = maxQuantity > 1;

		_gridContainer.SetItems(analysis.Targets, CreateCharacterBox, (box, candidate, _) =>
			box.Setup(Game.State.Party.GetMember(candidate.CharacterId), candidate));
	}

	private ItemTargetCharacterBox CreateCharacterBox()
	{
		if (TargetCharacterBoxScene is null)
		{
			throw new InvalidOperationException("TargetCharacterBoxScene is not assigned.");
		}

		var instance = TargetCharacterBoxScene.Instantiate();
		if (instance is not ItemTargetCharacterBox box)
		{
			instance.QueueFree();
			throw new InvalidOperationException("TargetCharacterBox scene root must be ItemTargetCharacterBox.");
		}

		box.TargetSelected += OnTargetSelected;
		return box;
	}

	private async void OnTargetSelected(string characterId)
	{
		if (_entry is null || _isUsing)
		{
			return;
		}

		if (!Game.State.Inventory.ContainsEntry(_entry) || _entry.Revision != _revision)
		{
			QueueFree();
			UIRoot.Instance.ShowSuggestion(Game.Ui["book.stale"]);
			return;
		}
		_isUsing = true;
		var entry = _entry;
		var owner = Game.CaptureOwner();
		var runsStory = false;
		try
		{
			await UseSelectedItemAsync();
		}
		catch (OperationCanceledException)
		{
			// 读档或关闭面板会取消尚未提交的选择。
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Using inventory item failed.", exception);
			if (owner.IsCurrent) UIRoot.Instance.ShowSuggestion(Game.Display.Ui("panel.unexpected"));
		}
		finally
		{
			if (runsStory && owner.IsCurrent && GodotObject.IsInstanceValid(UIRoot.Instance))
			{
				UIRoot.Instance.SetStoryPresentationActive(false);
			}
			_isUsing = false;
		}

		async Task UseSelectedItemAsync()
		{
			if (!owner.IsAlive(this) || !Game.State.Party.TryGetMember(characterId, out var character)) return;
			_quantityInput.Apply();
			var quantity = (int)_quantityInput.Value;
			var current = JianghuBook.Capture(this);
			int generation = _generation;
			bool Valid() => current() && _generation == generation && ReferenceEquals(_entry, entry) &&
				quantity == _quantityInput.Value && Game.State.Inventory.ContainsEntry(entry) && entry.Revision == _revision &&
				Game.State.Party.TryGetMember(characterId, out var member) && ReferenceEquals(member, character);
			var candidate = Game.ItemUseService.AnalyzeTarget(entry, character);
			if (!candidate.CanUse)
			{
				UIRoot.Instance.ShowSuggestion(candidate.Reason);
				return;
			}

			if (entry.Definition.UseEffects is [ForgetSkillItemUseEffectDefinition])
			{
				await ChooseSkillAsync(owner, entry, character, Valid);
				return;
			}

			var acceptPartialEffects = false;
			if (candidate.RequiresConfirmation)
			{
				var skippedEffectLines = candidate.SkippedEffects
					.Select(effect => ItemUseEffectFormatter.FormatCn(effect, Game.ContentRepository, Game.Display)
						.Replace('\n', ' '));
				var skipped = string.Join("\n", skippedEffectLines.Select(line => $"• {line}"));
				var confirmationText = Game.Display.Ui("bag.partial", skipped, Game.Display.Name(entry.Definition), quantity);
				acceptPartialEffects = await UIRoot.Instance.ShowConfirmAsync(
					confirmationText,
					ConfirmDialogTone.Warning);
				if (!acceptPartialEffects)
				{
					return;
				}
			}

			if (!Valid() || acceptPartialEffects &&
				!candidate.SkippedEffects.SequenceEqual(Game.ItemUseService.AnalyzeTarget(entry, character).SkippedEffects))
			{
				if (owner.IsAlive(this)) UIRoot.Instance.ShowSuggestion(Game.Ui["book.stale"]);
				return;
			}

			runsStory = entry.Definition.UseEffects is [RunStoryItemUseEffectDefinition];
			if (runsStory)
			{
				UIRoot.Instance.CloseMainPanel();
				UIRoot.Instance.SetStoryPresentationActive(true);
				QueueFree();
			}

			var result = await Game.ItemUseService.UseBatchAsync(entry, characterId, quantity, acceptPartialEffects);
			if (!owner.IsCurrent || (!runsStory && !owner.IsAlive(this))) return;
			if (!result.Success)
			{
				UIRoot.Instance.ShowSuggestion(result.Message);
				return;
			}

			if (entry.Definition is EquipmentDefinition)
			{
				Game.Audio.PlaySfx("音效.装备");
			}
			else if (entry.Definition.Type == ItemType.Booster)
			{
				Game.Audio.PlaySfx("音效.升级");
			}

			if (!result.Message.IsWhiteSpace())
			{
				UIRoot.Instance.ShowToast(result.Message);
			}
			if (!runsStory)
			{
				QueueFree();
			}
		}
	}

	private async Task ChooseSkillAsync(Game.StateOwner owner, InventoryEntry entry, CharacterInstance character, Func<bool> current)
	{
		var skills = Game.CharacterService.GetForgettableSkills(character).ToArray();
		var options = skills.Select(skill => skill switch
		{
			SpecialSkillInstance => Game.Display.Ui("hero.special_choice", Game.Display.Name(skill)),
			InternalSkillInstance => Game.Display.Ui("hero.internal_choice", Game.Display.Name(skill), skill.Level),
			_ => Game.Display.Ui("hero.external_choice", Game.Display.Name(skill), skill.Level),
		}).ToArray();
		// 与剧情选项同属 ModalLayer，选择时让出输入和显示层。
		Hide();
		int? index;
		try
		{
			index = await UIRoot.Instance.ShowCancelableChoicesAsync(
				null, Game.Display.Ui("hero.choose_forget", Game.Display.Name(character), Game.Display.Name(entry.Definition)), options);
		}
		finally
		{
			if (owner.IsAlive(this)) Show();
		}
		if (!owner.IsAlive(this) || index is not int selected) return;
		if (!current() || (uint)selected >= skills.Length ||
			!Game.CharacterService.GetForgettableSkills(character).Any(s => ReferenceEquals(skills[selected], s)))
		{
			UIRoot.Instance.ShowSuggestion(Game.Ui["book.stale"]);
			return;
		}
		var forgotten = Game.ItemUseService.UseForgetSkillItem(entry, skills[selected]);
		if (!owner.IsAlive(this)) return;
		if (!forgotten.Success)
		{
			UIRoot.Instance.ShowSuggestion(forgotten.Message);
			Refresh();
			return;
		}
		Game.Audio.PlaySfx("音效.恢复2");
		QueueFree();
	}
}
