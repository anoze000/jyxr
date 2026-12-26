using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Presentation.Battle;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Application;

namespace Game.Godot.UI.Battle;

public static class BattlePresenter
{
	internal static BattleHeaderView CreateHeader(BattleState state, BattleFlowStateKind mode)
	{
		ArgumentNullException.ThrowIfNull(state);
		var actingUnit = TryGetActingUnit(state);
		var title = actingUnit is null
			? Game.Display.Ui("battle.field")
			: Game.Display.Ui("battle.actor", Game.Display.Name(actingUnit.Character));
		var subtitle = mode switch
		{
			BattleFlowStateKind.WaitingTimeline => Game.Display.Ui("battle.wait"),
			BattleFlowStateKind.UnitActing => Game.Display.Ui("battle.select_action"),
			BattleFlowStateKind.SelectingMove => Game.Display.Ui("battle.move"),
			BattleFlowStateKind.SelectingSkillTarget => Game.Display.Ui("battle.aim_skill"),
			BattleFlowStateKind.SelectingItem => Game.Display.Ui("battle.item"),
			BattleFlowStateKind.SelectingItemTarget => Game.Display.Ui("battle.aim_item"),
			BattleFlowStateKind.PresentingAction => Game.Display.Ui("battle.acting"),
			BattleFlowStateKind.AutomatedTurn => Game.Display.Ui("battle.auto"),
			BattleFlowStateKind.BattleEnded => Game.Display.Ui("battle.ended"),
			_ => string.Empty,
		};
		return new BattleHeaderView(title, subtitle, state.Tick);
	}

	public static IReadOnlyList<BattleCellView> CreateCells(
		BattleState state,
		int playerTeam,
		IReadOnlyDictionary<string, GridPosition>? presentedUnitPositions = null)
	{
		ArgumentNullException.ThrowIfNull(state);

		var actingUnitId = state.CurrentAction?.ActingUnitId;
		var unitsByPosition = state.Units
			.Where(static unit => unit.IsAlive)
			.ToDictionary(
				unit => presentedUnitPositions is not null &&
					presentedUnitPositions.TryGetValue(unit.Id, out var presentedPosition)
						? presentedPosition
						: unit.Position,
				static unit => unit);
		var cells = new List<BattleCellView>(state.Grid.Width * state.Grid.Height);
		for (var y = 0; y < state.Grid.Height; y++)
		{
			for (var x = 0; x < state.Grid.Width; x++)
			{
				var position = new GridPosition(x, y);
				unitsByPosition.TryGetValue(position, out var unit);
				cells.Add(new BattleCellView(
					position,
					string.Empty,
					unit is not null,
					unit?.Team == playerTeam,
					unit is not null && !unit.IsAlive,
					unit is not null && string.Equals(unit.Id, actingUnitId, StringComparison.Ordinal)));
			}
		}

		return cells;
	}

	public static BattleUnitPanelView CreateUnitPanel(BattleState state)
	{
		ArgumentNullException.ThrowIfNull(state);
		var unit = TryGetActingUnit(state);
		if (unit is null)
		{
			return new BattleUnitPanelView(Game.Display.Ui("battle.no_actor"), string.Empty);
		}

		var detail =
			$"HP {unit.Hp}/{unit.MaxHp}\n" +
			$"MP {unit.Mp}/{unit.MaxMp}\n" +
			Game.Display.Ui("battle.rage_meter", unit.Rage) +
			Game.Display.Ui("battle.action_meter", (int)Math.Round(unit.ActionGauge, MidpointRounding.AwayFromZero)) +
			Game.Display.Ui("battle.speed_meter", $"{unit.ActionSpeed:0.##}") +
			Game.Display.Ui("battle.movement", unit.MovePower);
		return new BattleUnitPanelView(Game.Display.Name(unit.Character), detail);
	}

	public static IReadOnlyList<BattleSkillOptionView> CreateSkillList(BattleState state, BattleEngine engine, BattleUnit unit)
	{
		ArgumentNullException.ThrowIfNull(state);
		ArgumentNullException.ThrowIfNull(engine);
		ArgumentNullException.ThrowIfNull(unit);

		return BattleSkillCatalog.CollectSelectableSkills(unit)
			.Select(skill => engine.EvaluateSkillAvailability(state, unit.Id, skill))
			.Select(availability => new BattleSkillOptionView(
				availability,
				FormatSkillPrice(availability)))
			.ToList();
	}

	internal static string DescribeCost(BattleSkillAvailability quote) => quote.IsAvailable
		? FormatSkillPrice(quote)
		: $"{FormatSkillPrice(quote)}\n{ResolveUnavailableSkillText(quote)}";

	private static string ResolveUnavailableSkillText(BattleSkillAvailability availability) => availability.Status switch
	{
		BattleSkillAvailabilityStatus.Cooldown => Game.Display.Ui("battle.cooldown", availability.RemainingCooldown),
		BattleSkillAvailabilityStatus.Disabled => Game.Display.Ui("battle.sealed"),
		BattleSkillAvailabilityStatus.NotEnoughMp => Game.Display.Ui("battle.insufficient_mp"),
		BattleSkillAvailabilityStatus.NotEnoughRage => Game.Display.Ui("battle.insufficient_rage"),
		_ => Game.Display.Ui("battle.ready"),
	};

	private static string FormatSkillPrice(BattleSkillAvailability option)
	{
		var when = option.ChargeAt switch
		{
			SkillChargePoint.Hit => Game.Display.Ui("battle.on_first_hit"),
			SkillChargePoint.Success => Game.Display.Ui("battle.on_success"),
			SkillChargePoint.EachHit => Game.Display.Ui("battle.on_each_hit"),
			_ => "",
		};
		var uses = option.RemainingUses is int left ? Game.Display.Ui("battle.uses", left) : "";
		return Game.Display.Ui("battle.price", Game.Display.Name(option.Skill), when, option.MpCost, option.Skill.RageCost, uses);
	}

	public static IReadOnlyList<BattleItemView> CreateItemList(Inventory inventory)
	{
		ArgumentNullException.ThrowIfNull(inventory);
		return inventory.Entries
			.Where(static entry => BattleItemTargeting.IsBattleItem(entry.Definition))
			.Select(static entry => new BattleItemView(entry, FormatInventoryEntry(entry)))
			.ToList();
	}

	public static BattleSettlementView CreateSettlementView(bool isWin, OrdinaryBattleVictorySettlement? settlement,
		string title, string? reason)
	{
		if (!isWin || settlement is null)
		{
			return new BattleSettlementView(
				title,
				reason ?? string.Empty,
				string.Empty,
				[],
				Game.Display.Ui("battle.accept"));
		}

		var detail = Game.Display.Ui("battle.payment", settlement.Silver, settlement.ExperiencePerMember);
		var yuanbao = settlement.Rewards.OfType<YuanbaoRewardGrant>().Sum(static reward => reward.Quantity);
		if (yuanbao > 0)
		{
			detail += Game.Display.Ui("battle.currency", yuanbao);
		}

		return new BattleSettlementView(
			title,
			reason == null ? detail : $"{reason}　{detail}",
			Game.Display.Ui("battle.loot"),
			CreateRewardItems(settlement.Rewards),
			Game.Display.Ui("battle.accept"));
	}

	public static BattleUnit? TryGetActingUnit(BattleState state) =>
		state.CurrentAction is { } context
			? state.TryGetUnit(context.ActingUnitId)
			: null;

	private static string FormatInventoryEntry(InventoryEntry entry) =>
		entry switch
		{
			StackInventoryEntry stack => $"{Game.Display.Name(stack.Definition)} x{stack.Quantity}",
			EquipmentInstanceInventoryEntry equipment => Game.Display.Name(equipment.Equipment.Definition),
			_ => Game.Display.Name(entry.Definition),
		};

	private static List<BattleSettlementRewardView> CreateRewardItems(IReadOnlyList<RewardGrant> rewards)
	{
		ArgumentNullException.ThrowIfNull(rewards);

		var entries = new List<BattleSettlementRewardView>(rewards.Count);
		long entryNumber = 1;
		foreach (var reward in rewards)
		{
			switch (reward)
			{
				case StackItemRewardGrant stack:
					entries.Add(new BattleSettlementInventoryRewardView(
						new StackInventoryEntry(entryNumber++, stack.Item, stack.Quantity)));
					break;
				case EquipmentRewardGrant equipment:
					var extraAffixes = equipment.Rolls.SelectMany(static roll => roll.Affixes).ToArray();
					var equipmentInstance = new EquipmentInstance(
						$"settlement_reward_{entryNumber:D8}",
						equipment.Equipment,
						extraAffixes);
					entries.Add(new BattleSettlementInventoryRewardView(
						new EquipmentInstanceInventoryEntry(entryNumber++, equipmentInstance)));
					break;
				case SkillMaxLevelRewardGrant fragment:
					entries.Add(new BattleSettlementSkillFragmentRewardView(
						fragment.Kind switch
						{
							SkillFragmentKind.External when Game.ContentRepository.TryGetExternalSkill(fragment.SkillId, out var external)
								=> Game.Display.Ui("battle.fragment", Game.Display.Name(external)),
							SkillFragmentKind.Internal when Game.ContentRepository.TryGetInternalSkill(fragment.SkillId, out var inner)
								=> Game.Display.Ui("battle.fragment", Game.Display.Name(inner)),
							_ => fragment.DisplayName
						},
						fragment.Kind,
						fragment.SkillId,
						fragment.Quantity));
					break;
				case YuanbaoRewardGrant:
					break;
				default:
					throw new NotSupportedException($"Unsupported reward grant type '{reward.GetType().Name}'.");
			}
		}

		return entries;
	}
}

public sealed record BattleHeaderView(string Title, string Subtitle, long TimelineTick);

public sealed record BattleCellView(
	GridPosition Position,
	string Label,
	bool HasUnit,
	bool IsPlayerUnit,
	bool IsDead,
	bool IsActing);

public sealed record BattleUnitPanelView(string Title, string Detail);

public sealed record BattleSkillOptionView(BattleSkillAvailability Availability, string Label)
{
	public SkillInstance Skill => Availability.Skill;

	public bool IsAvailable => Availability.IsAvailable;
}

public sealed record BattleItemView(InventoryEntry Entry, string Label);

public sealed record BattleSettlementView(
	string Title,
	string Detail,
	string RewardHeader,
	IReadOnlyList<BattleSettlementRewardView> RewardEntries,
	string ConfirmText);

public abstract record BattleSettlementRewardView(string DisplayName);

public sealed record BattleSettlementInventoryRewardView(InventoryEntry Entry)
	: BattleSettlementRewardView(Game.Display.Name(Entry.Definition));

public sealed record BattleSettlementSkillFragmentRewardView(
	string DisplayName,
	SkillFragmentKind Kind,
	string SkillId,
	int Quantity) : BattleSettlementRewardView(DisplayName);
