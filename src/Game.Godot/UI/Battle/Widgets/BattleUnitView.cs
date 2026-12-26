using System.Globalization;
using Game.Application.Formatters;
using Game.Core.Battle;
using Game.Core.Definitions;
using Godot;

namespace Game.Godot.UI.Battle;

public partial class BattleUnitView : Node2D
{
	private static readonly StringName LibraryKey = new(string.Empty);

	private static readonly Color PlayerBarColor = new(0.78f, 0.18f, 0.18f, 1f);
	private static readonly Color EnemyBarColor = new(0.6f, 0.12f, 0.12f, 1f);
	private static readonly Color ManaBarColor = new(0.2f, 0.48f, 0.9f, 1f);
	private static readonly Color GaugeBarColor = new(0.95f, 0.95f, 0.95f, 1f);
	private static readonly Color RagePipColor = new(1f, 0.78f, 0.1f, 1f);
	private static readonly Color EnemyNameColor = new("FFA995");

	private Sprite2D _sprite = null!;
	private Sprite2D _activeArrow = null!;
	private AnimationPlayer _animationPlayer = null!;
	private AnimationTree _animationTree = null!;
	private AnimationNodeStateMachinePlayback _stateMachine = null!;
	private AnimationLibrary? _animationLibrary;
	private Control _tooltipHitArea = null!;
	private Label _nameLabel = null!;
	private RichTextLabel _buffListLabel = null!;
	private ProgressBar _hpBar = null!;
	private ProgressBar _mpBar = null!;
	private ProgressBar _gaugeBar = null!;
	private ProgressBar? _meter;
	private Label? _reading;
	private BattleMeter? _value;
	private VBoxContainer _ragePips = null!;
	private Control _speechBubble = null!;
	private TextureRect _speechHead = null!;
	private Label _speechLabel = null!;
	private Texture2D? _portraitTexture;
	private Texture2D? _defaultTexture;
	private double _speechRemaining;
	private BattleFramePlayer? _frames;
	private ActorVisual? _appearance;
	private BattleFacing _facing;
	private BattlePose _pose;
	private Game.StateOwner _owner;
	private long _movement;
	private long _generation = -1;

	internal long Generation => _generation;
	internal long BeginMovement() => ++_movement;
	internal bool Moving(long token) => token == _movement && _owner.IsAlive(this);
	internal void CancelMovement() => _movement++;

	public string UnitId { get; private set; } = string.Empty;

	public override void _Ready()
	{
		_sprite = GetNode<Sprite2D>("%Sprite");
		_defaultTexture = _sprite.Texture;
		_activeArrow = GetNode<Sprite2D>("%ActiveArrow");
		_animationPlayer = GetNode<AnimationPlayer>("%AnimationPlayer");
		_animationTree = GetNode<AnimationTree>("%AnimationTree");
		_stateMachine = _animationTree.Get("parameters/playback").As<AnimationNodeStateMachinePlayback>();
		_tooltipHitArea = GetNode<Control>("%TooltipHitArea");
		LocaleFonts.Attach(_tooltipHitArea);
		_nameLabel = GetNode<Label>("%NameLabel");
		LocaleFonts.Attach(_nameLabel.GetParent());
		_buffListLabel = GetNode<RichTextLabel>("%BuffListLabel");
		_hpBar = GetNode<ProgressBar>("%HpBar");
		_mpBar = GetNode<ProgressBar>("%MpBar");
		_gaugeBar = GetNode<ProgressBar>("%GaugeBar");
		var themes = UIRoot.Instance.Themes;
		_buffListLabel.AddThemeStyleboxOverride("normal", JianghuTheme.Flat(new Color("211A16DC"), new Color("8D724C"), 1, 3));
		_buffListLabel.FitContent = false;
		_buffListLabel.ClipContents = true;
		_buffListLabel.AutowrapMode = TextServer.AutowrapMode.Off;
		_buffListLabel.AddThemeFontSizeOverride("normal_font_size", 20);
		_nameLabel.LabelSettings = null;
		_nameLabel.AddThemeFontSizeOverride("font_size", 22);
		_nameLabel.AddThemeColorOverride("font_color", Colors.White);
		_nameLabel.AddThemeStyleboxOverride("normal", JianghuTheme.Flat(new Color("241B17CA"), Colors.Transparent, 0, 2));
		_nameLabel.AddThemeColorOverride("font_outline_color", new Color("170F0B"));
		_nameLabel.AddThemeConstantOverride("outline_size", 5);
		JianghuBook.Place(_nameLabel, -10, 6, 140, 41);
		_nameLabel.ClipText = true;
		_nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		_nameLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
		_hpBar.GetParent<Control>().MouseFilter = Control.MouseFilterEnum.Ignore;
		themes.Mount(_nameLabel.GetParent<Control>(), "battle");
		themes.Identify(_hpBar, "unit-bar");
		_ragePips = GetNode<VBoxContainer>("%RagePips");
		_speechBubble = GetNode<Control>("%SpeechBubble");
		_speechHead = GetNode<TextureRect>("%SpeechHead");
		_speechLabel = GetNode<Label>("%SpeechLabel");
		_animationTree.Active = false;
		_owner = Game.CaptureOwner();
	}

	internal static string Vitals(int hp, int maxHp, int mp, int maxMp, int rage) =>
		Game.Display.Ui("battle.vitals", hp, maxHp, mp, maxMp, rage, BattleUnit.MaxRage);

	public void Configure(BattleBoardUnitVisual unit)
	{
		ArgumentNullException.ThrowIfNull(unit);

		bool newLife = _generation != unit.Generation || unit.UnitId != UnitId;
		bool changed = newLife || _appearance != unit.Appearance || Visible != unit.IsAlive;
		if (changed)
		{
			_frames?.Stop();
			_sprite.Visible = true;
			_pose = BattlePose.Idle;
			if (newLife || !unit.IsAlive)
			{
				CancelMovement();
				_speechBubble.Hide();
				_speechRemaining = 0;
			}
		}
		_generation = unit.Generation;
		_appearance = unit.Appearance;
		UnitId = unit.UnitId;
		SetAnimationSet(unit.AnimationLibrary);
		SetFacing(unit.Facing);
		if (changed && unit.IsAlive && (_appearance != null || _frames != null)) PlayIdle();
		if (!unit.IsAlive) _frames?.Stop();
		_portraitTexture = unit.PortraitTexture;

		_nameLabel.SelfModulate = unit.IsPlayerUnit ? new Color("FFDF79") : EnemyNameColor;
		UpdateBar(_hpBar, unit.Hp, unit.MaxHp, unit.IsPlayerUnit ? PlayerBarColor : EnemyBarColor);
		UIRoot.Instance.Themes.Health(_hpBar, unit.IsAlive ? unit.Hp : 0, unit.MaxHp);
		UpdateBar(_mpBar, unit.Mp, unit.MaxMp, ManaBarColor);
		UpdateBar(_gaugeBar, unit.ActionGauge, 100, GaugeBarColor);
		UpdateRagePips(unit.Rage);
		ShowReadout(unit.Name, unit.Hp, unit.MaxHp, unit.Mp, unit.MaxMp, unit.Rage, unit.Buffs, unit.IsAlive ? unit.Meter : null);
		_activeArrow.Visible = unit.IsActing;
		Visible = unit.IsAlive;
		Modulate = Colors.White;
	}

	internal void ShowReadout(string name, int hp, int maxHp, int mp, int maxMp, int rage,
		IReadOnlyList<BattleBoardBuffVisual> buffs, BattleMeter? meter)
	{
		_nameLabel.Text = name;
		UpdateBuffList(buffs);
		var conditions = string.Join('\n', buffs.Select(b => $"{b.Name} {b.Level} · {b.RemainingTurns}"));
		_tooltipHitArea.TooltipText = name + "\n" + Vitals(hp, maxHp, mp, maxMp, rage)
			+ (meter is { Tooltip: true } ? $"\n{meter.Text}" : "")
			+ (conditions.Length == 0 ? "" : "\n" + conditions);
		UpdateMeter(meter);
	}

	private void UpdateMeter(BattleMeter? value)
	{
		_value = value;
		if (value == null)
		{
			if (_meter != null) _meter.Visible = false;
			return;
		}
		if (_meter == null)
		{
			_meter = new ProgressBar
			{
				Name = "FeedbackMeter", ShowPercentage = false, Step = 0,
				MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, 23)
			};
			_meter.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = new Color("142233e0") });
			_meter.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = new Color("268785") });
			_hpBar.GetParent().AddChild(_meter);
			_reading = new Label
			{
				Name = "Reading", HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore,
				ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
			};
			_reading.AddThemeFontSizeOverride("font_size", 17);
			_reading.AddThemeColorOverride("font_color", Colors.White);
			_reading.AddThemeColorOverride("font_outline_color", Colors.Black);
			_reading.AddThemeConstantOverride("outline_size", 3);
			_meter.AddChild(_reading);
			_reading.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
			_hpBar.VisibilityChanged += RefreshMeterVisibility;
			_mpBar.VisibilityChanged += RefreshMeterVisibility;
		}
		_meter.MaxValue = value.Maximum;
		_meter.Value = Math.Min(value.Value, value.Maximum);
		_reading!.Text = value.Text;
		RefreshMeterVisibility();
	}

	private void RefreshMeterVisibility()
	{
		if (_meter != null) _meter.Visible = _value != null && _hpBar.Visible && _mpBar.Visible;
	}

	public void ShowSpeech(string text)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(text);
		_speechLabel.Text = text;
		_speechHead.Texture = _portraitTexture;
		_speechBubble.Visible = true;
		_speechRemaining = Game.ContentRepository.Timing.SpeechMs;
	}

	public override void _Process(double delta)
	{
		if (_speechRemaining <= 0) return;
		_speechRemaining -= delta * 1000;
		if (_speechRemaining <= 0 || !_owner.IsAlive(this))
		{
			_speechRemaining = 0;
			_speechBubble.Hide();
		}
	}

	internal void ResetPresentation()
	{
		_speechRemaining = 0;
		_speechBubble.Hide();
		if (Visible) PlayIdle();
	}

	public void PlayIdle()
	{
		PlayPose(BattlePose.Idle, "idle");
	}

	public void PlayMoveLoop()
	{
		PlayPose(BattlePose.Move, "move");
	}

	public void PlayAttack(Action? completed = null)
	{
		PlayPose(BattlePose.Attack, "attack");
		completed?.Invoke();
	}

	public void PlayHit(Action? completed = null)
	{
		PlayPose(BattlePose.Hit, "hit");
		completed?.Invoke();
	}

	public void ApplyFacing(BattleFacing facing)
	{
		SetFacing(facing);
	}

	private void SetAnimationSet(AnimationLibrary? animationLibrary)
	{
		if (ReferenceEquals(_animationLibrary, animationLibrary) ||
			(_animationLibrary is not null &&
				animationLibrary is not null &&
				_animationLibrary.ResourcePath == animationLibrary.ResourcePath))
		{
			return;
		}

		if (_animationLibrary != null && animationLibrary == null)
		{
			_animationTree.Active = false;
			_sprite.Texture = _defaultTexture;
		}
		if (_animationPlayer.HasAnimationLibrary(LibraryKey))
		{
			_animationPlayer.RemoveAnimationLibrary(LibraryKey);
		}

		_animationLibrary = animationLibrary;
		if (animationLibrary is not null)
		{
			_animationPlayer.AddAnimationLibrary(LibraryKey, animationLibrary);
		}

		_animationTree.Active = animationLibrary is not null;
		PlayIdle();
	}

	private void SetFacing(BattleFacing facing)
	{
		_sprite.Scale = new Vector2(facing == BattleFacing.Right ? 1f : -1f, 1f);
		if (_facing == facing) return;
		_facing = facing;
		if (_frames?.Playing == true && !TryFrames(_pose))
			TravelAnimation(_pose.ToString().ToLowerInvariant());
	}

	private void PlayPose(BattlePose pose, string libraryAction)
	{
		_pose = pose;
		if (_appearance != null && TryFrames(pose)) return;
		_frames?.Stop();
		_sprite.Visible = true;
		TravelAnimation(libraryAction);
	}

	private bool TryFrames(BattlePose pose)
	{
		if (!_owner.IsAlive(this) || _appearance == null) return false;
		if (_frames == null)
		{
			_frames = new BattleFramePlayer { Name = "PoseFrames", TextureFilter = TextureFilterEnum.Nearest };
			AddChild(_frames);
		}
		long life = Generation;
		bool Current() => life == Generation && _owner.IsAlive(this);
		void Completed()
		{
			_sprite.Visible = true;
			if (Current() && pose != BattlePose.Idle) PlayIdle();
		}
		bool Start(VisualClip? clip, bool loop) => clip != null &&
			_frames.Play(clip, _facing, loop, Current, Completed);
		bool active = Start(_appearance.For(pose), pose is BattlePose.Idle or BattlePose.Move);
		if (!active && pose != BattlePose.Idle && _appearance.Form != null)
			active = Start(_appearance.Idle, true);
		_sprite.Visible = !active;
		return active;
	}

	private void TravelAnimation(string animationName)
	{
		var stateName = new StringName(animationName);
		if (!_animationTree.Active || !_animationPlayer.HasAnimation(stateName))
		{
			return;
		}

		_stateMachine.Travel(stateName);
	}

	private static void UpdateBar(ProgressBar bar, int current, int max, Color color)
	{
		bar.MaxValue = Math.Max(max, 1);
		bar.Value = Mathf.Clamp(current, 0, Math.Max(max, 1));
		UIRoot.Instance.Themes.BarTint(bar, color);
	}

	private void UpdateRagePips(int rage)
	{
		var currentRage = Math.Clamp(rage, 0, BattleUnit.MaxRage);
		for (var index = 0; index < _ragePips.GetChildCount(); index++)
		{
			if (_ragePips.GetChild(index) is not ColorRect pip)
			{
				continue;
			}

			pip.Visible = index < currentRage;
			pip.Color = RagePipColor;
		}
	}

	private void UpdateBuffList(IReadOnlyList<BattleBoardBuffVisual> buffs)
	{
		if (buffs.Count == 0)
		{
			_buffListLabel.Text = string.Empty;
			_buffListLabel.Visible = false;
			return;
		}

		_buffListLabel.Text = string.Join('\n', buffs.Take(4).Select(FormatBuffLine))
			+ (buffs.Count > 4 ? $"\n+{buffs.Count - 4}" : "");
		_buffListLabel.Visible = true;
	}

	private static string FormatBuffLine(BattleBoardBuffVisual buff)
	{
		var levelText = buff.Level == 0 ? string.Empty : buff.Level.ToString(CultureInfo.InvariantCulture);
		var turnsText = buff.RemainingTurns.ToString(CultureInfo.InvariantCulture);
		var color = buff.IsDebuff ? "#FF9881" : "#FFE07C";
		var name = buff.Name.Replace("[", "[lb]", StringComparison.Ordinal);
		return $"[color={color}]{name}{levelText} {turnsText}[/color]";
	}
}
