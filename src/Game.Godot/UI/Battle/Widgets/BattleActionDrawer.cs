using Godot;

namespace Game.Godot.UI.Battle;

public partial class BattleActionDrawer : Control
{
	private const double TransitionDurationSeconds = 0.2d;
	private const float CollapsedMargin = 10f;

	[Export]
	public NodePath ActionBarBackgroundPath { get; set; } = null!;

	private TextureRect _actionBarBackground = null!;
	private Control _actionButtons = null!;
	private TextureButton _avatar = null!;
	private Control _avatarFrame = null!;
	private Tween? _transition;
	private Vector2 _expandedAvatarPosition;
	private Vector2 _collapsedAvatarPosition;
	private Vector2 _expandedFramePosition;
	private Vector2 _collapsedFramePosition;
	private bool _isExpanded = true;
	public BaseButton MoveButton { get; private set; } = null!;
	public BaseButton StatusButton { get; private set; } = null!;
	public BaseButton ItemButton { get; private set; } = null!;
	public BaseButton RestButton { get; private set; } = null!;
	public BaseButton EndButton { get; private set; } = null!;

	public override void _Ready()
	{
		GetNode<Button>("%EndButton").Text = Game.Display.Ui("battle.end");
		_actionBarBackground = GetNode<TextureRect>(ActionBarBackgroundPath);
		_actionButtons = GetNode<Control>("%ActionButtons");
		_avatar = GetNode<TextureButton>("%Avatar");
		_avatarFrame = GetNode<Control>("%AvatarFrame");
		MoveButton = GetNode<BaseButton>("%MoveButton");
		StatusButton = GetNode<BaseButton>("%StatusButton");
		ItemButton = GetNode<BaseButton>("%ItemButton");
		RestButton = GetNode<BaseButton>("%RestButton");
		EndButton = GetNode<BaseButton>("%EndButton");

		// Keep the original painted controls, but confine every hit area to the lower strip.
		int column = 0;
		foreach (var action in new[] { RestButton, ItemButton, StatusButton, MoveButton })
		{
			action.Scale = new(.7f, .7f);
			action.Position = new(-143 - 130 * column++, -155);
		}
		_avatar.Scale = new(.8f, .8f);
		_avatarFrame.Scale = new(.8f, .8f);
		_avatar.Position = new(-672, -182);
		_avatarFrame.Position = new(-684, -172);
		EndButton.Position = new(-327, -82);
		Game.OnLanguageChanged(this, () =>
		{
			GetNode<Button>("%EndButton").Text = Game.Display.Ui("battle.end");
			_avatar.TooltipText = Game.Display.Ui(_isExpanded ? "battle.collapse" : "battle.expand");
		});
		_expandedAvatarPosition = _avatar.Position;
		_expandedFramePosition = _avatarFrame.Position;
		var collapsedOffset = new Vector2(
			-CollapsedMargin - _avatarFrame.Position.X - _avatarFrame.Size.X * _avatarFrame.Scale.X,
			-CollapsedMargin - _avatarFrame.Position.Y - _avatarFrame.Size.Y * _avatarFrame.Scale.Y);
		_collapsedAvatarPosition = _expandedAvatarPosition + collapsedOffset;
		_collapsedFramePosition = _expandedFramePosition + collapsedOffset;

		_avatar.Pressed += Toggle;
		ApplyExpandedState();
	}

	public override void _ExitTree()
	{
		_transition?.Kill();
		_transition = null;
		base._ExitTree();
	}

	public void SetAvatar(Texture2D? texture) => _avatar.TextureNormal = texture;

	private void Toggle()
	{
		_isExpanded = !_isExpanded;
		_avatar.Disabled = true;
		_transition?.Kill();

		if (_isExpanded)
		{
			_actionBarBackground.Show();
			_actionButtons.Show();
		}
		else
		{
			_actionBarBackground.Hide();
			_actionButtons.Hide();
		}

		if (ReadingTypography.Current.Motion.Reduced)
		{
			_avatar.Position = _isExpanded ? _expandedAvatarPosition : _collapsedAvatarPosition;
			_avatarFrame.Position = _isExpanded ? _expandedFramePosition : _collapsedFramePosition;
			CompleteTransition();
			return;
		}
		_transition = CreateTween();
		_transition
			.TweenProperty(
				_avatar,
				"position",
				_isExpanded ? _expandedAvatarPosition : _collapsedAvatarPosition,
				TransitionDurationSeconds)
			.SetTrans(Tween.TransitionType.Cubic)
			.SetEase(Tween.EaseType.Out);
		_transition
			.Parallel()
			.TweenProperty(
				_avatarFrame,
				"position",
				_isExpanded ? _expandedFramePosition : _collapsedFramePosition,
				TransitionDurationSeconds)
			.SetTrans(Tween.TransitionType.Cubic)
			.SetEase(Tween.EaseType.Out);
		_transition.TweenCallback(Callable.From(CompleteTransition));
	}

	private void CompleteTransition()
	{
		_transition = null;
		_avatar.TooltipText = _isExpanded ? Game.Display.Ui("battle.collapse") : Game.Display.Ui("battle.expand");
		_avatar.Disabled = false;
	}

	private void ApplyExpandedState()
	{
		_isExpanded = true;
		_avatar.Position = _expandedAvatarPosition;
		_avatarFrame.Position = _expandedFramePosition;
		_actionBarBackground.Show();
		_actionButtons.Show();
		_avatar.TooltipText = Game.Display.Ui("battle.collapse");
		_avatar.Disabled = false;
	}
}
