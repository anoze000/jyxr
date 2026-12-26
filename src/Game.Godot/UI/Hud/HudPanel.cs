using System.Globalization;
using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

public partial class HudPanel : Control
{
	private string? _language;
	private Label _mapLabel = null!;
	private Label _dateTimeLabel = null!;
	private Label _silverLabel = null!;
	private Label _goldLabel = null!;
	private TextureRect _runInfo = null!;
	private AvatarBox _heroBox = null!;
	private JyButton _heroButton = null!;
	private JyButton _teamButton = null!;
	private JyButton _backpackButton = null!;
	private JyButton _logButton = null!;
	private JyButton _systemButton = null!;

	public override void _Ready()
	{
		_mapLabel = GetNode<Label>("%MapLabel");
		_dateTimeLabel = GetNode<Label>("%DataTimeLabel");
		_silverLabel = GetNode<Label>("%SilverIngotLabel");
		_goldLabel = GetNode<Label>("%GlodIngotLabel");
		_runInfo = GetNode<TextureRect>("%RunInfo");
		_heroBox = GetNode<AvatarBox>("%HeroBox");
		_heroButton = GetNode<JyButton>("%HeroButton");
		_teamButton = GetNode<JyButton>("%TeamButton");
		_backpackButton = GetNode<JyButton>("%BackpackButton");
		_logButton = GetNode<JyButton>("%LogButton");
		_systemButton = GetNode<JyButton>("%SystemButton");

		var bar = GetNode<Control>("TopBar");
		bar.MouseFilter = MouseFilterEnum.Ignore;
		foreach (var decoration in bar.GetChildren().OfType<TextureRect>()) decoration.MouseFilter = MouseFilterEnum.Ignore;
		bar.GetNode<Panel>("ShadowPanel").MouseFilter = MouseFilterEnum.Ignore;
		GetNode<TextureRect>("BottomRight/MenueButtonGroup/Frame").MouseFilter = MouseFilterEnum.Ignore;
		JianghuTheme.Caption(_mapLabel, 34, true);
		JianghuTheme.Caption(_dateTimeLabel, 28);
		foreach (var currency in new[] { _silverLabel, _goldLabel })
		{
			JianghuTheme.Caption(currency, 26);
			currency.ThemeTypeVariation = JianghuTheme.Number;
		}
		_heroButton.Pressed += OnHeroButtonPressed;
		_teamButton.Pressed += OnTeamButtonPressed;
		_backpackButton.Pressed += () => UIRoot.Instance.ShowInventoryPanel();
		_logButton.Pressed += () => UIRoot.Instance.ShowGameLogPanel();
		_systemButton.Pressed += () => UIRoot.Instance.ShowSystemPanel();
	}

	public void Refresh()
	{
		if (!Game.IsInitialized)
		{
			return;
		}

		if (_language != Game.TextLanguage)
		{
			_language = Game.TextLanguage;
			GetNode<Control>("TopBar").Theme = JianghuTheme.Create(Presentation.Reading.VisualArea.Battle, null, _language);
		}
		_heroButton.TooltipText = Game.Display.Ui("panel.player");
		_backpackButton.TooltipText = Game.Display.Ui("panel.item");
		_logButton.TooltipText = Game.Display.Ui("panel.journal");
		_teamButton.TooltipText = Game.Display.Ui("panel.party");
		_systemButton.TooltipText = Game.Display.Ui("panel.system");
		_mapLabel.Text = ResolveCurrentMapName();
		_dateTimeLabel.Text = ClockFormatter.FormatDateTime(Game.State.Clock, Game.Display);
		_silverLabel.Text = Game.State.Currency.Silver.ToString(CultureInfo.InvariantCulture);
		_goldLabel.Text = Game.Profile.Yuanbao.ToString(CultureInfo.InvariantCulture);
		_runInfo.TooltipText = string.Join('\n', ResolveCurrentMapName(), _dateTimeLabel.Text,
			$"{Game.Display.Ui("panel.silver")} {_silverLabel.Text}    {Game.Display.Ui("panel.gold")} {_goldLabel.Text}",
			BuildAdventureInfoTooltip(Game.State.Adventure));
		_heroBox.SetAvatarTexture(ResolveHeroPortrait());
	}

	private void OnHeroButtonPressed() => UIRoot.Instance.ShowHeroPanel();

	private void OnTeamButtonPressed() => UIRoot.Instance.ShowPartyPanel();

	private static string ResolveCurrentMapName()
	{
		var mapId = Game.State.Location.CurrentMapId;
		if (string.IsNullOrWhiteSpace(mapId))
		{
			return string.Empty;
		}

		if (Game.ContentRepository.TryGetMap(mapId, out var map))
		{
			return Game.Display.Name(map);
		}

		Game.Logger.Warning($"HUD map definition is missing: {mapId}");
		return mapId;
	}

	private static Texture2D? ResolveHeroPortrait()
	{
		var hero = TryGetHero();
		return hero is null
			? null
			: AssetResolver.LoadTexture(hero.Portrait);
	}

	private static CharacterInstance? TryGetHero()
	{
		var party = Game.State.Party;
		if (party.TryGetMember(PartyAccess.HeroCharacterId, out var hero))
		{
			return hero;
		}

		return party.Members is [var first, ..] ? first : null;
	}

	private static string BuildAdventureInfoTooltip(AdventureState adventure) =>
		Game.Display.Ui("hud.difficulty", GameDifficultyFormatter.FormatNameCn(adventure.Difficulty, Game.Display), adventure.Round);
}
