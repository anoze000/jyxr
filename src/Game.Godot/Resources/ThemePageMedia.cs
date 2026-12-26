using Game.Content.Loading;
using Game.Content.Themes;
using Godot;

namespace Game.Godot.Resources;

/// <summary>Owns just the visual layers and cues attached to one live page. Does not select a theme.</summary>
public sealed class ThemePageMedia : IDisposable
{
	private sealed record Picture(ThemeResource Resource, Control View, Label? Caption, bool WasVisible);

	private static readonly HashSet<ThemePageMedia> Pages = [];
	private readonly Control _page;
	private readonly string _theme;
	private readonly MediaOwner _owner;
	private readonly SceneTree _tree;
	private readonly IDisposable _language;
	private readonly List<Picture> _pictures = [];
	private readonly List<(Control View, AnimatedSprite2D Sprite)> _animations = [];
	private AudioStreamPlayer? _sound;
	private bool _disposed;

	public ThemePageMedia(Control page, string theme)
	{
		if (!Game.IsInitialized || !GodotObject.IsInstanceValid(page) || !page.IsInsideTree() || page.IsQueuedForDeletion())
			throw new InvalidOperationException("请在运行中的界面上绑定主题。");
		if (!AssetResolver.Themes.Ids.Contains(theme))
			throw new ArgumentException($"当前组合未装配主题 {theme}。", nameof(theme));
		_page = page;
		_theme = theme;
		_tree = page.GetTree();
		_owner = new MediaOwner(page);
		_language = Game.Session.Events.Subscribe<Game.LanguageChanged>(_ => RefreshLanguage(Game.TextLanguage));
		_page.TreeExiting += Dispose;
		_tree.ProcessFrame += CheckOwner;
		Pages.Add(this);
	}

	public bool IsActive => !_disposed && _owner.IsCurrent;

	// Persistent roots may outlive a session. Release synchronously on successful handoff only.
	internal static void ReleaseAll()
	{
		foreach (var page in Pages.ToArray()) page.Dispose();
	}

	private void CheckOwner()
	{
		if (!IsActive) Dispose();
		else if (_sound != null && GodotObject.IsInstanceValid(_sound) && _sound.Playing &&
			!Game.UserSettings.Current.SfxEnabled) _sound.Stop();
	}

	public Control? AddImage(string slot, Label? caption = null)
	{
		if (!IsActive || AssetResolver.Themes.Find(_theme, slot) is not { } item || item.Kind == "sound")
			return null;
		if (item.Kind == "animation") return AddAnimation(item);
		if (!item.ContainsText) caption = null;
		if (caption != null && (!_page.IsAncestorOf(caption) || _pictures.Any(p => p.Caption == caption)))
			throw new ArgumentException("带字图应独占本页的一个文字标签。", nameof(caption));

		var edges = item.Borders;
		Control view = item.Kind == "ninePatch" ? new NinePatchRect
		{
			PatchMarginLeft = edges[0], PatchMarginTop = edges[1],
			PatchMarginRight = edges[2], PatchMarginBottom = edges[3]
		} : new TextureRect
		{
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			StretchMode = item.Kind switch
			{
				"tile" => TextureRect.StretchModeEnum.Tile,
				"icon" => TextureRect.StretchModeEnum.KeepAspectCentered,
				_ => TextureRect.StretchModeEnum.Scale
			}
		};
		view.MouseFilter = Control.MouseFilterEnum.Ignore;
		var picture = new Picture(item, view, caption, caption?.Visible ?? false);
		_pictures.Add(picture);
		_page.AddChild(view);
		Draw(picture, Game.TextLanguage);
		return view;
	}

	public void RefreshLanguage(string locale)
	{
		if (!IsActive) return;
		foreach (var picture in _pictures)
			if (AssetResolver.Media.HasVariants(MediaAssetKind.Texture, picture.Resource.Key))
				Draw(picture, locale);
	}

	private static void Draw(Picture picture, string locale)
	{
		var view = picture.View;
		if (!GodotObject.IsInstanceValid(view) || view.IsQueuedForDeletion()) return;
		var texture = AssetResolver.LoadTexture(picture.Resource.Key, locale);
		if (view is NinePatchRect patch) patch.Texture = texture;
		else ((TextureRect)view).Texture = texture;
		view.Visible = texture != null;
		if (picture.Caption is { } caption && GodotObject.IsInstanceValid(caption))
			caption.Visible = picture.WasVisible && texture == null;
	}

	private Control? AddAnimation(ThemeResource item)
	{
		var frames = AssetResolver.Media.Frames(item.Key, item.Action!, item.Direction!);
		var animation = new SpriteFrames();
		// At 1 frame per second Godot's relative duration is exactly the authored time in seconds.
		animation.SetAnimationSpeed("default", 1);
		animation.SetAnimationLoopMode("default", item.Loop ? SpriteFrames.LoopMode.Linear : SpriteFrames.LoopMode.None);
		bool any = false;
		foreach (var frame in frames)
		{
			var texture = AssetResolver.LoadFrame(item.Key, item.Action!, item.Direction!, frame.Frame);
			any |= texture != null;
			animation.AddFrame("default", texture, frame.Milliseconds / 1000f);
		}
		if (!any)
		{
			animation.Dispose();
			return null;
		}

		var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
		var sprite = new AnimatedSprite2D { SpriteFrames = animation, Centered = false };
		void Align()
		{
			var frame = frames[sprite.Frame];
			sprite.Offset = new Vector2(frame.AnchorX, frame.AnchorY);
		}
		sprite.FrameChanged += Align;
		root.AddChild(sprite);
		_page.AddChild(root);
		_animations.Add((root, sprite));
		Align();
		sprite.Play();
		return root;
	}

	// One presentation-only cue channel per page, routed through the normal SFX bus.
	public bool PlaySound(string slot)
	{
		if (!IsActive || _tree.Paused || !Game.UserSettings.Current.SfxEnabled ||
			AssetResolver.Themes.Find(_theme, slot) is not { Kind: "sound" } cue ||
			AssetResolver.LoadAudio(cue.Key) is not { } stream) return false;
		if (_sound == null || !GodotObject.IsInstanceValid(_sound) || _sound.IsQueuedForDeletion())
		{
			_sound = new AudioStreamPlayer { Bus = "SFX" };
			_page.AddChild(_sound);
		}
		_sound.Stream = stream;
		_sound.Play();
		return true;
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		Pages.Remove(this);
		_language.Dispose();
		_owner.Dispose();
		if (GodotObject.IsInstanceValid(_tree)) _tree.ProcessFrame -= CheckOwner;
		if (GodotObject.IsInstanceValid(_page)) _page.TreeExiting -= Dispose;
		if (_sound != null && GodotObject.IsInstanceValid(_sound))
		{
			_sound.Stop();
			_sound.Stream = null;
			_sound.QueueFree();
		}
		foreach (var (view, sprite) in _animations)
		{
			if (GodotObject.IsInstanceValid(sprite)) sprite.Stop();
			Remove(view);
		}
		foreach (var picture in _pictures)
		{
			if (picture.Caption is { } caption && GodotObject.IsInstanceValid(caption))
				caption.Visible = picture.WasVisible;
			Remove(picture.View);
		}
		_animations.Clear();
		_pictures.Clear();

		static void Remove(Control view)
		{
			if (!GodotObject.IsInstanceValid(view)) return;
			view.Hide();
			view.QueueFree();
		}
	}
}
