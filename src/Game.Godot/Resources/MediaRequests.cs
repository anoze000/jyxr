using Game.Content.Loading;
using Game.Core.Model.Character;
using Godot;

namespace Game.Godot.Resources;

// A load may replace state under the same scene. A scene may also change without a load.
internal sealed class MediaOwner : IDisposable
{
	private readonly Node _target;
	private readonly Game.StateOwner _owner = Game.CaptureOwner();
	private readonly Node? _scene;
	private readonly Control? _map = World.Instance.CurrentScene;
	private bool _expired;
	public MediaIndex Index { get; } = AssetResolver.Media;

	public MediaOwner(Node target)
	{
		_target = target;
		_scene = target.GetTree().CurrentScene;
		target.TreeExiting += Dispose;
	}

	public bool IsCurrent => !_expired && _owner.IsAlive(_target) && ReferenceEquals(Index, AssetResolver.Media) &&
		ReferenceEquals(_scene, _target.GetTree().CurrentScene) && (_scene == null || _owner.IsAlive(_scene)) &&
		ReferenceEquals(_map, World.Instance.CurrentScene) && (_map == null || _owner.IsAlive(_map));

	public void Dispose()
	{
		if (_expired) return;
		_expired = true;
		if (GodotObject.IsInstanceValid(_target)) _target.TreeExiting -= Dispose;
	}
}

// Use one channel per independently playing view. Capture the returned frame in
// its completion callback: a frame number alone cannot identify a playback.
public sealed class MediaFrameChannel(Node target) : IDisposable
{
	private MediaOwner? _owner;
	private IReadOnlyList<MediaSelection> _frames = [];
	private Frame? _pending;
	internal bool IsCurrent => _owner?.IsCurrent == true;

	public sealed class Frame
	{
		internal Frame(MediaSelection selection, Texture2D? texture) => (Selection, Texture) = (selection, texture);
		public MediaSelection Selection { get; }
		public Texture2D? Texture { get; }
	}

	public Frame? Start(string key, string action, string direction)
	{
		Stop();
		if (!GodotObject.IsInstanceValid(target) || !target.IsInsideTree() || target.IsQueuedForDeletion()) return null;
		_frames = AssetResolver.Media.Frames(key, action, direction);
		if (_frames.Count == 0) return null;
		_owner = new MediaOwner(target);
		if (_owner.IsCurrent) return Issue(0);
		Stop();
		return null;
	}

	// Only a true result with no next frame means this sequence has finished.
	public bool TryAdvance(Frame completed, out Frame? next)
	{
		next = null;
		if (_pending == null || !ReferenceEquals(_pending, completed)) return false;
		if (_owner?.IsCurrent != true)
		{
			Stop();
			return false;
		}
		_pending = null;
		if (completed.Selection.Frame < _frames.Count) next = Issue(completed.Selection.Frame);
		else Stop();
		return true;
	}

	private Frame Issue(int index)
	{
		var item = _frames[index];
		return _pending = new(item, AssetResolver.LoadFrame(item.Key, item.Action!, item.Direction!, item.Frame));
	}

	public void Dispose() => Stop();

	public void Stop()
	{
		_owner?.Dispose();
		_pending = null;
		_owner = null;
		_frames = [];
	}
}

internal sealed class PortraitSelection : IDisposable
{
	private readonly MediaOwner _owner;
	private readonly string _characterId;
	private readonly CharacterInstance _character;
	private readonly MediaPreview? _local;
	private readonly Dictionary<string, Texture2D> _images = new(StringComparer.Ordinal);
	private bool _closed;

	public PortraitSelection(Node target, string characterId, string sourceMod)
	{
		_characterId = characterId;
		if (!Game.State.Party.TryGetMember(characterId, out var character))
			throw new InvalidOperationException($"队伍中没有人物：{characterId}");
		_character = character;
		Choices = Game.Config.SelectablePortraitIds;
		if (sourceMod.Length > 0)
		{
			var index = AssetResolver.Media;
			_local = index.PreviewTextures(sourceMod, Choices);
			// A local chooser with only corrupt files would otherwise have no enabled
			// slot and no way to finish the story. Decode lazily beyond the first success.
			Choices = Choices.Where(key => _local.CanApply(index, key)).ToArray();
			if (!Choices.Any(key => LoadLocal(key) != null))
				throw new InvalidOperationException($"包 {sourceMod} 没有可用于当前组合的候选头像。");
		}
		_owner = new MediaOwner(target);
	}

	public IReadOnlyList<string> Choices { get; }
	public bool Local => _local != null;
	public bool IsCurrent => !_closed && _owner.IsCurrent &&
		Game.State.Party.TryGetMember(_characterId, out var current) && ReferenceEquals(current, _character);

	public Texture2D? Load(string key)
	{
		if (!IsCurrent || !Choices.Contains(key, StringComparer.Ordinal)) return null;
		return _local == null ? AssetResolver.LoadTexture(key) : LoadLocal(key);
	}

	private Texture2D? LoadLocal(string key)
	{
		if (_images.TryGetValue(key, out var cached)) return cached;
		var texture = AssetResolver.LoadPreview(_local!, key);
		if (texture != null) _images.Add(key, texture);
		return texture;
	}

	public bool TryApply(string key)
	{
		if (!IsCurrent || !Choices.Contains(key) ||
			(_local != null && (!_images.ContainsKey(key) || !_local.CanApply(AssetResolver.Media, key)))) return false;
		Dispose();
		Game.CharacterService.SetCharacterPortrait(_characterId, key);
		return true;
	}

	public void Dispose()
	{
		_closed = true;
		_owner.Dispose();
		_images.Clear();
	}
}
