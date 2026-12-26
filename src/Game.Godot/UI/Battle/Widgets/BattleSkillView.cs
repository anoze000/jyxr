using Godot;

namespace Game.Godot.UI.Battle;

public partial class BattleSkillView : Node2D
{
	private readonly StringName _libraryKey = new(string.Empty);
	private AnimationPlayer _animationPlayer = null!;

	public override void _Ready()
	{
		_animationPlayer = GetNode<AnimationPlayer>("%AnimationPlayer");
	}

	internal static async Task WaitForClipAsync(AnimationPlayer player, StringName clip)
	{
		// A stopped or looping one-shot must release the caller, even without AnimationFinished.
		var animation = player.GetAnimation(clip);
		double remaining = (animation?.Length ?? 0f) + 0.05d;
		while (IsInstanceValid(player) && player.IsInsideTree() && !player.IsQueuedForDeletion() &&
			player.IsPlaying() && player.CurrentAnimation == clip && remaining > 0)
		{
			var tree = player.GetTree();
			await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
			if (!IsInstanceValid(player) || !player.IsInsideTree()) break;
			if (!tree.Paused) remaining -= player.GetProcessDeltaTime() * Math.Max(0.01, Math.Abs(player.SpeedScale));
		}
	}

	public void Play(AnimationLibrary? animationLibrary)
	{
		_ = PlayAsync(animationLibrary);
	}

	public async Task PlayAsync(AnimationLibrary? animationLibrary)
	{
		if (animationLibrary is null)
		{
			QueueFree();
			return;
		}

		if (_animationPlayer.HasAnimationLibrary(_libraryKey))
		{
			_animationPlayer.RemoveAnimationLibrary(_libraryKey);
		}

		_animationPlayer.AddAnimationLibrary(_libraryKey, animationLibrary);
		var defaultAnimation = new StringName("default");
		if (!_animationPlayer.HasAnimation(defaultAnimation))
		{
			QueueFree();
			return;
		}

		_animationPlayer.Play(defaultAnimation);
		await WaitForClipAsync(_animationPlayer, defaultAnimation);
		if (GodotObject.IsInstanceValid(this) && !IsQueuedForDeletion())
		{
			QueueFree();
		}
	}
}
