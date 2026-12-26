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

	public override void _Ready()
	{
		base._Ready();
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_itemLabel = GetNode<Label>("%ItemLabel");
		_hintLabel = GetNode<Label>("%HintLabel");
		_quantityInput = GetNode<SpinBox>("%QuantityInput");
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
		_itemLabel.Text = _entry.Definition.Name;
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
			if (owner.IsCurrent) UIRoot.Instance.ShowSuggestion(exception.Message);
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
			var candidate = Game.ItemUseService.AnalyzeTarget(entry, character);
			if (!candidate.CanUse)
			{
				UIRoot.Instance.ShowSuggestion(candidate.Reason);
				return;
			}

			if (entry.Definition.UseEffects is [ForgetSkillItemUseEffectDefinition])
			{
				await ChooseSkillAsync(owner, entry, character);
				return;
			}

			var acceptPartialEffects = false;
			if (candidate.RequiresConfirmation)
			{
				var skippedEffectLines = candidate.SkippedEffects
					.Select(effect => ItemUseEffectFormatter.FormatCn(effect, Game.ContentRepository)
						.Replace('\n', ' '));
				var confirmationText =
					$"以下效果不会生效：\n{string.Join("\n", skippedEffectLines.Select(line => $"• {line}"))}\n\n仍要使用【{entry.Definition.Name}】×{quantity}吗？";
				acceptPartialEffects = await UIRoot.Instance.ShowConfirmAsync(
					confirmationText,
					ConfirmDialogTone.Warning);
				if (!acceptPartialEffects)
				{
					return;
				}
			}

			if (!owner.IsAlive(this))
			{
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

	private async Task ChooseSkillAsync(Game.StateOwner owner, InventoryEntry entry, CharacterInstance character)
	{
		var skills = Game.CharacterService.GetForgettableSkills(character).ToArray();
		var options = skills.Select(skill => skill switch
		{
			SpecialSkillInstance => $"特技　{skill.Name}",
			InternalSkillInstance => $"内功　{skill.Name}（{skill.Level}级）",
			_ => $"外功　{skill.Name}（{skill.Level}级）",
		}).ToArray();
		// 与剧情选项同属 ModalLayer，选择时让出输入和显示层。
		Hide();
		int? index;
		try
		{
			index = await UIRoot.Instance.ShowCancelableChoicesAsync(
				null, $"【{character.Name}】要遗忘哪项技能？选中后消耗一本【{entry.Definition.Name}】。", options);
		}
		finally
		{
			if (owner.IsAlive(this)) Show();
		}
		if (!owner.IsAlive(this) || index is not int selected) return;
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
