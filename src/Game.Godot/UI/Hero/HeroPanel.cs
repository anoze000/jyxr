using System.Globalization;
using System.Text;
using Game.Application;
using Game.Core.Definitions;
using Game.Presentation.Hero;
using Godot;

namespace Game.Godot.UI;

public partial class HeroPanel : JyPanel
{
	private const string AchievementGroup = "nick";

	[Export]
	public PackedScene SkillBoxScene { get; set; } = null!;

	private TabContainer _heroTabContainer = null!;
	private JyButton _adventureTabButton = null!;
	private JyButton _achievementTabButton = null!;
	private JyButton _masteryTabButton = null!;
	private RichTextLabel _adventurePageSubtitle = null!;
	private RichTextLabel _profileStatsLabel = null!;
	private global::Godot.Timer _profileStatsRefreshTimer = null!;
	private CheckBox _previewCheckBox = null!;
	private Label _completionLabel = null!;
	private RichTextLabel _achievementLabel = null!;
	private HeroSkillMasteryView _masteryView = null!;
	private bool _isMasteryViewInitialized;
	private readonly List<IDisposable> _subscriptions = [];

	public override void _Ready()
	{
		base._Ready();
		void Localize()
		{
			GetNode<Label>("ContentRoot/TabButtonRow/AdventureTabButton/Label").Text = Game.Display.Ui("panel.adventure");
			GetNode<Label>("ContentRoot/TabButtonRow/AchievementTabButton/Label").Text = Game.Display.Ui("panel.achievement");
			GetNode<Label>("ContentRoot/TabButtonRow/MasteryTabButton/Label").Text = Game.Display.Ui("panel.mastery");
			GetNode<Label>("ContentRoot/HeroTabContainer/AchievementTab/Label").Text = Game.Display.Ui("panel.achievement_hint");
			GetNode<CheckBox>("%PreviewCheckBox").Text = Game.Display.Ui("panel.preview");
			GetNode<Label>("ContentRoot/HeroTabContainer/MasteryTab/Label").Text = Game.Display.Ui("panel.mastery_hint");
			GetNode<CheckBox>("%MasteryPreviewHardMaxCheckBox").Text = Game.Display.Ui("panel.preview");
			GetNode<Label>("ContentRoot/HeroTabContainer/MasteryTab/HBoxContainer/AllButton/Label").Text = Game.Display.Ui("bag.all");
			GetNode<Label>("ContentRoot/HeroTabContainer/MasteryTab/HBoxContainer/QuanzhangButton/Label").Text = Game.Display.Ui("stat.quanzhang");
			GetNode<Label>("ContentRoot/HeroTabContainer/MasteryTab/HBoxContainer/JianfaButton/Label").Text = Game.Display.Ui("stat.jianfa");
			GetNode<Label>("ContentRoot/HeroTabContainer/MasteryTab/HBoxContainer/DaofaButton/Label").Text = Game.Display.Ui("stat.daofa");
			GetNode<Label>("ContentRoot/HeroTabContainer/MasteryTab/HBoxContainer/QimenButton/Label").Text = Game.Display.Ui("stat.qimen");
			GetNode<Label>("ContentRoot/HeroTabContainer/MasteryTab/HBoxContainer/NeigongButton/Label").Text = Game.Display.Ui("effect.internal");
		}
		Localize();
		_heroTabContainer = GetNode<TabContainer>("%HeroTabContainer");
		_adventureTabButton = GetNode<JyButton>("%AdventureTabButton");
		_achievementTabButton = GetNode<JyButton>("%AchievementTabButton");
		_masteryTabButton = GetNode<JyButton>("%MasteryTabButton");
		_adventurePageSubtitle = GetNode<RichTextLabel>("%AdventurePageSubtitle");
		_profileStatsLabel = GetNode<RichTextLabel>("%ProfileStatsLabel");
		_profileStatsRefreshTimer = GetNode<global::Godot.Timer>("%ProfileStatsRefreshTimer");
		_previewCheckBox = GetNode<CheckBox>("%PreviewCheckBox");
		_completionLabel = GetNode<Label>("%CompletionLabel");
		_achievementLabel = GetNode<RichTextLabel>("%AchievementLabel");
		_masteryView = CreateMasteryView();

		_adventureTabButton.Pressed += () => ShowTab(0);
		_achievementTabButton.Pressed += () => ShowTab(1);
		_masteryTabButton.Pressed += () => ShowTab(2);
		_previewCheckBox.Toggled += OnPreviewToggled;
		_profileStatsRefreshTimer.Timeout += OnProfileStatsRefreshTimeout;
		_subscriptions.Add(Game.Session.Events.Subscribe<ProfileChangedEvent>(OnProfileChanged));
		_subscriptions.Add(Game.Session.Events.Subscribe<ProfileLoadedEvent>(OnProfileLoaded));
		_subscriptions.Add(Game.Session.Events.Subscribe<AchievementUnlockedEvent>(OnAchievementUnlocked));
		_subscriptions.Add(Game.Session.Events.Subscribe<AdventureStateChangedEvent>(OnAdventureStateChanged));
		_subscriptions.Add(Game.Session.Events.Subscribe<SaveLoadedEvent>(OnSaveLoaded));

		_heroTabContainer.Theme = null;
		_heroTabContainer.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
		var stats = _heroTabContainer.GetNode<PanelContainer>("AdventureTab/ScrollContainer/AdventureContentCenter/AdventureSurface");
		var surface = new StyleBoxFlat { BgColor = new Color("203B3A"), BorderColor = new Color("987547") };
		surface.SetBorderWidthAll(2);
		surface.SetContentMarginAll(22);
		stats.AddThemeStyleboxOverride("panel", surface);
		JianghuBook.LabelStyle(_completionLabel);
		foreach (var key in new[] { "AchievementTab", "MasteryTab" })
		{
			var hint = _heroTabContainer.GetNode<Label>(key + "/Label");
			JianghuBook.LabelStyle(hint);
			hint.AddThemeFontSizeOverride("font_size", 27);
		}
		JianghuBook.Open(this, "hero", Presentation.Reading.VisualArea.Character);
		var row = GetNode<Control>("ContentRoot/TabButtonRow");
		row.Size = new(1220,112);
		row.Position = new(240,135);
		foreach (var tab in new[] { _adventureTabButton, _achievementTabButton, _masteryTabButton })
		{
			tab.TextureNormal = (row.GetThemeStylebox("normal", "Button") as StyleBoxTexture)?.Texture ?? tab.TextureNormal;
			tab.IgnoreTextureSize = true;
			tab.StretchMode = TextureButton.StretchModeEnum.Scale;
			var label = tab.GetNode<Label>("Label");
			JianghuBook.LabelStyle(label, true);
			label.AddThemeColorOverride("font_color", new Color("FFE9BC"));
		}
		Game.OnLanguageChanged(this, () =>
		{
			Localize();
			RenderAdventure();
			RenderProfileStats();
			RenderAchievements();
			if (_isMasteryViewInitialized) _masteryView.Render();
		});
		Game.PlayTimeService.Checkpoint();
		RenderAdventure();
		RenderProfileStats();
		RenderAchievements();
		ShowTab(0);
	}

	public override void _ExitTree()
	{
		foreach (var subscription in _subscriptions)
		{
			subscription.Dispose();
		}

		_subscriptions.Clear();
	}

	private void ShowTab(int index)
	{
		if (index == 2 && !_isMasteryViewInitialized)
		{
			_masteryView.Initialize();
			_isMasteryViewInitialized = true;
		}

		_heroTabContainer.CurrentTab = index;
	}

	private void OnProfileChanged(ProfileChangedEvent _)
	{
		RenderProfileStats();
		RenderAchievements();
	}

	private void OnProfileLoaded(ProfileLoadedEvent _)
	{
		RenderProfileStats();
		RenderAchievements();
	}

	private void OnAchievementUnlocked(AchievementUnlockedEvent _) => RenderAchievements();

	private void OnAdventureStateChanged(AdventureStateChangedEvent _) => RenderAdventure();

	private void OnSaveLoaded(SaveLoadedEvent _)
	{
		RenderAdventure();
		RenderProfileStats();
		RenderAchievements();
	}

	private void OnProfileStatsRefreshTimeout()
	{
		Game.PlayTimeService.Checkpoint();
		RenderProfileStats();
	}

	private void RenderAdventure()
	{
		var adventure = Game.State.Adventure;
		var noRegretTag = adventure.NoRegret
			? $" [color=#c58aa7]【{Game.Display.Ui("hero.no_regret")}】[/color]"
			: string.Empty;
		var builder = new StringBuilder(
			$"[center][font_size=34][color=#f0ebe3]{Game.Display.Ui("hero.adventure")}[/color][/font_size]\n[table=5]");
		AppendAdventureStat(builder, Game.Display.Ui("hero.sect"), ResolveSectName(), "#fbf8f1");
		AppendAdventureStat(builder, Game.Display.Ui("hero.morality"), adventure.Morality.ToString(CultureInfo.InvariantCulture), "#fbf8f1");
		AppendAdventureStat(
			builder,
			Game.Display.Ui("hero.difficulty"),
			GameDifficultyFormatter.FormatNameCn(adventure.Difficulty, Game.Display) + noRegretTag,
			"#d86b62");
		AppendAdventureStat(builder, Game.Display.Ui("hero.round"), adventure.Round.ToString(CultureInfo.InvariantCulture), "#fbf8f1");
		AppendAdventureStat(
			builder,
			Game.Display.Ui("hero.max_hp_mp"),
			Game.CharacterResourceLimitPolicy.GetMaxHpMp().ToString(CultureInfo.InvariantCulture),
			"#fbf8f1");
		builder.Append($"[/table]\n[font_size=32][color=#f0ebe3]{Game.Display.Ui("hero.favor")}[/color][/font_size]\n");
		AppendFavorabilityGrid(builder);
		builder.Append("[/center]");
		_adventurePageSubtitle.Text = builder.ToString();
	}

	private void RenderProfileStats()
	{
		var profile = Game.Profile;
		var builder = new StringBuilder(
			$"[center][font_size=34][color=#f0ebe3]{Game.Display.Ui("hero.career")}[/color][/font_size]\n[table=3]");
		AppendProfileStat(builder, Game.Display.Ui("hero.death_count"), profile.DeathCount.ToString(CultureInfo.InvariantCulture), "#d86b62");
		AppendProfileStat(builder, Game.Display.Ui("hero.save_count"), profile.SaveCount.ToString(CultureInfo.InvariantCulture), "#fbf8f1");
		AppendProfileStat(builder, Game.Display.Ui("hero.kill_count"), profile.KillCount.ToString(CultureInfo.InvariantCulture), "#fbf8f1");
		AppendProfileStat(builder, Game.Display.Ui("hero.win_count"), profile.CompletionCount.ToString(CultureInfo.InvariantCulture), "#fbf8f1");
		AppendProfileStat(builder, Game.Display.Ui("hero.max_round"), profile.HighestRound.ToString(CultureInfo.InvariantCulture), "#fbf8f1");
		AppendProfileStat(builder, Game.Display.Ui("hero.play_time"), PlayTimeFormatter.FormatHoursAndMinutes(profile.TotalPlayTimeSeconds, Game.Display), "#fbf8f1");
		builder.Append("[/table][/center]");
		_profileStatsLabel.Text = builder.ToString();
	}

	private static void AppendAdventureStat(StringBuilder builder, string title, string value, string valueColor)
	{
		builder.Append("[cell expand=1 shrink=false padding=18,12,18,12][center][font_size=32][color=#e8e2d9]");
		builder.Append(title);
		builder.Append("[/color][/font_size]\n[font_size=38][color=");
		builder.Append(valueColor);
		builder.Append(']');
		builder.Append(value);
		builder.Append("[/color][/font_size][/center][/cell]");
	}

	private static void AppendProfileStat(StringBuilder builder, string title, string value, string valueColor)
	{
		builder.Append("[cell expand=1 shrink=false padding=30,14,30,14][center][font_size=32][color=#e8e2d9]");
		builder.Append(title);
		builder.Append("[/color][/font_size]\n[font_size=40][color=");
		builder.Append(valueColor);
		builder.Append(']');
		builder.Append(value);
		builder.Append("[/color][/font_size][/center][/cell]");
	}

	private static void AppendFavorabilityGrid(StringBuilder builder)
	{
		var favorabilityViews = HeroFavorabilityPresenter.Build(
			Game.State.Adventure,
			Game.State.Party,
			Game.ContentRepository,
			Game.Display);
		if (favorabilityViews.Count == 0)
		{
			builder.Append($"[font_size=32][color=#bbb5ab]{Game.Display.Ui("hero.empty")}[/color][/font_size]");
			return;
		}

		builder.Append("[table=4]");
		foreach (var favorability in favorabilityViews)
		{
			builder.Append("[cell expand=1 shrink=false padding=18,8,18,8][center][font_size=32][color=#f0ebe3]");
			builder.Append(favorability.DisplayName);
			builder.Append("[/color]  [color=#fbf8f1]");
			builder.Append(favorability.Value);
			builder.Append("[/color][/font_size][/center][/cell]");
		}
		builder.Append("[/table]");
	}

	private void RenderAchievements()
	{
		var achievements = Game.ContentRepository.GetResourcesByGroup(AchievementGroup);
		_completionLabel.Text = BuildCompletionText(achievements);
		_achievementLabel.Text = JianghuBook.Ink(BuildAchievementsText(achievements, _previewCheckBox.ButtonPressed));
	}

	private HeroSkillMasteryView CreateMasteryView() =>
		new(
			GetNode<VirtualGrid>("%VirtualGrid"),
			SkillBoxScene,
			new HeroSkillMasteryPresenter(
				Game.ContentRepository,
				Game.SkillMaxLevelPolicy,
				Game.Config.AbsoluteSkillMaxLevel),
			GetNode<JyButton>("%AllButton"),
			GetNode<JyButton>("%QuanzhangButton"),
			GetNode<JyButton>("%JianfaButton"),
			GetNode<JyButton>("%DaofaButton"),
			GetNode<JyButton>("%QimenButton"),
			GetNode<JyButton>("%NeigongButton"),
			GetNode<CheckBox>("%MasteryPreviewHardMaxCheckBox"));

	private void OnPreviewToggled(bool _) =>
		RenderAchievements();

	private static string BuildAchievementsText(
		IReadOnlyList<ResourceDefinition> achievements,
		bool isPreviewEnabled)
	{
		var builder = new StringBuilder();
		for (var index = 0; index < achievements.Count; index++)
		{
			var achievement = achievements[index];
			var title = GetAchievementTitle(achievement);
			var description = Game.Display.Resource(achievement).Trim();
			var isUnlocked = Game.Profile.IsAchievementUnlocked(title);
			var color = isUnlocked ? "green" : "red";

			builder.Append("[color=");
			builder.Append(color);
			builder.Append(']');
			builder.Append(Game.Display.Read(achievement, "displayName", title));
			if (isUnlocked || isPreviewEnabled)
			{
				if (!string.IsNullOrWhiteSpace(description))
				{
					builder.Append(": ");
					builder.Append(description);
				}
			}
			else
			{
				builder.Append(Game.Display.Ui("hero.locked"));
			}
			builder.Append("[/color]");

			if (index < achievements.Count - 1)
			{
				builder.AppendLine();
			}
		}

		return builder.ToString();
	}

	private static string BuildCompletionText(IReadOnlyList<ResourceDefinition> achievements)
	{
		if (achievements.Count == 0)
		{
			return Game.Display.Ui("hero.completion", "0.00");
		}

		var unlockedCount = achievements.Count(achievement => Game.Profile.IsAchievementUnlocked(GetAchievementTitle(achievement)));
		var completionRate = unlockedCount * 100d / achievements.Count;
		return Game.Display.Ui("hero.completion", completionRate.ToString("0.00", CultureInfo.InvariantCulture));
	}

	private static string ResolveSectName()
	{
		var sectId = Game.State.Adventure.SectId;
		if (string.IsNullOrWhiteSpace(sectId))
		{
			return Game.Display.Ui("hero.no_sect");
		}

		if (Game.ContentRepository.TryGetSect(sectId, out var sect))
		{
			return Game.Display.Name(sect);
		}

		Game.Logger.Warning($"Hero panel sect definition is missing: {sectId}");
		return sectId;
	}

	private static string GetAchievementTitle(ResourceDefinition achievement)
	{
		const string prefix = "nick.";
		return achievement.Id.StartsWith(prefix, StringComparison.Ordinal)
			? achievement.Id[prefix.Length..]
			: achievement.Id;
	}
}
