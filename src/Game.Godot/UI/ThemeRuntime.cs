using Game.Application;
using Game.Content.Loading;
using Game.Content.Themes;
using Game.Godot.Resources;
using Game.Presentation.Reading;
using Godot;
using System.Text;

namespace Game.Godot.UI;

/// <summary>One explicit theme per environment. The nearest registered page owns a control.</summary>
public sealed class ThemeRuntime(ThemeScope scope) : IDisposable
{
	private sealed record Page(Control Root, string Key);
	private sealed record Target(string Role, string? Id, BaseButton? CaptionOf = null);
	private sealed class Binding(Page page, Target target, Control node)
	{
		public Page Page => page;
		public Target Target => target;
		public ThemePaint Paint { get; } = new(node);
		public ControlStyle? Style;
		public VisualState State;
		public bool Visible;
		public Action? Down, Up;
		public bool Held;
	}

	private readonly Dictionary<Control, Page> _pages = [];
	private readonly Dictionary<Control, Target> _targets = [];
	private readonly Dictionary<Control, VisualState> _marks = [];
	private readonly HashSet<Control> _lowHealth = [];
	private readonly Dictionary<Control, Dictionary<string, ReadingConditionFrame>> _flags = [];
	private readonly Dictionary<Control, Binding> _bound = [];
	private readonly Dictionary<(Control, string), ThemePageMedia> _sounds = [];
	private readonly HashSet<Control> _pending = [];
	private ThemeCascade? _cascade;
	private SceneTree? _tree;
	private MediaIndex? _media;
	private ReadingPreferences _preferences = ReadingPreferences.Default;
	private string? _language;
	private bool _disposed;

	public SimpleTheme? Current => _cascade?.Theme;
	public ControlStyle? Trace(Control node) => _bound.GetValueOrDefault(node)?.Style;
	public string? LauncherLanguage { get; set; }
	public int PlayedCues { get; private set; }
	internal long Revision { get; private set; }

	public void Mount(Control root, string page)
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		ThemeCascade.RequirePage(scope, page);
		if (!root.IsInsideTree() || root.IsQueuedForDeletion()) throw new ArgumentException("需要活动页面。");
		if (_tree == null)
		{
			_tree = root.GetTree();
			_tree.NodeRemoved += Remove;
			if (_cascade != null) Listen();
		}
		if (_pages.TryGetValue(root, out var prior) && prior.Key == page) return;
		if (prior != null) throw new InvalidOperationException("同一页面不能重复登记为不同目标。");
		_pages.Add(root, new(root, page));
		foreach (var child in _bound.Keys.Where(c => c == root || root.IsAncestorOf(c)).ToArray())
		{
			if (Owner(child) == _bound[child].Page) continue;
			Unbind(child);
			Forget(child);
		}
		if (_cascade != null) Scan(root);
	}

	public void Identify(Control node, string role, string? id = null)
	{
		var page = Owner(node) ?? throw new ArgumentException("请先登记控件所属页面。");
		ThemeCascade.RequireTarget(scope, page.Key, role, id);
		var target = new Target(role, id);
		if (_targets.GetValueOrDefault(node) == target) return;
		_targets[node] = target;
		Unbind(node);
		if (_cascade != null) Attach(node);
		if (role == "ink-button" && node is BaseButton button)
			foreach (var caption in button.GetChildren().OfType<Control>().Where(child => child is Label or RichTextLabel))
			{
				_targets[caption] = new(role, id, button);
				Unbind(caption);
				if (_cascade != null) Attach(caption);
			}
	}

	// Built-in public presentation state; a page can also supply its own named F62 condition.
	internal void BarTint(ProgressBar bar, Color color)
	{
		if (_bound.TryGetValue(bar, out var binding) && binding.Paint.NativeBarTint.HasValue)
			binding.Paint.NativeBarTint = color;
		else bar.Modulate = color;
	}

	internal void Health(ProgressBar bar, int current, int maximum)
	{
		bool low = maximum > 0 && current > 0 && (long)current * 10 < (long)maximum * 3;
		if (low ? _lowHealth.Add(bar) : _lowHealth.Remove(bar)) Refresh(bar);
	}

	public void Mark(Control node, VisualState mark, bool enabled)
	{
		if (mark is not (VisualState.Selected or VisualState.Pinned) || Owner(node) == null)
			throw new ArgumentException("只可标注本页选中或固定状态。");
		var old = _marks.GetValueOrDefault(node);
		var next = enabled ? old | mark : old & ~mark;
		if (next == old) return;
		if (next == 0) _marks.Remove(node);
		else _marks[node] = next;
		if (_bound.TryGetValue(node, out var binding)) Update(node, binding);
	}

	// The page supplies an already captured F62 frame. No expression or value crosses into the skin.
	public bool Observe(Control node, string flag, ReadingConditionFrame frame, string key, out string? diagnostic)
	{
		if (scope != ThemeScope.Game || !ThemeCatalog.IsFlag(flag) || Owner(node) == null)
			throw new ArgumentException("仅游戏页面可以发布已登记的条件状态。");
		bool valid = frame.TryEvaluate(key, out bool value, out diagnostic);
		if (!_flags.TryGetValue(node, out var flags)) _flags[node] = flags = [];
		bool before = flags.ContainsKey(flag);
		if (valid && value) flags[flag] = frame;
		else flags.Remove(flag);
		if (flags.Count == 0) _flags.Remove(node);
		if (before != (valid && value)) Refresh(node);
		return valid;
	}

	internal void Apply(SimpleTheme theme)
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		var media = scope == ThemeScope.Game ? AssetResolver.Media : null;
		var next = new SimpleThemeImporter(scope, media).Import(Encoding.UTF8.GetBytes(theme.Document.GetRawText()), theme.Source);
		if (Current?.Source == next.Source && Current.Document.GetRawText() == next.Document.GetRawText() && _media == media)
			return;
		Reset();
		Revision++;
		_media = media;
		_cascade = new(next);
		if (_tree == null) return;
		Listen();
		foreach (var root in _pages.Keys) Scan(root);
	}

	private void Listen()
	{
		_tree!.NodeAdded += Added;
		_tree.ProcessFrame += Tick;
		ReadEnvironment();
	}

	private bool ReadEnvironment()
	{
		var language = scope == ThemeScope.Launcher ? LauncherLanguage : Game.IsInitialized ? Game.TextLanguage : null;
		var prefs = scope == ThemeScope.Game ? ReadingTypography.Current : ReadingPreferences.Default;
		if (_language == language && _preferences == prefs) return false;
		_language = language;
		_preferences = prefs;
		return true;
	}

	private Page? Owner(Control node)
	{
		for (Node? parent = node; parent != null; parent = parent.GetParent())
		{
			// Neither the recovery window nor its file picker belongs to the selected skin.
			if (scope == ThemeScope.Game && parent is ModLauncher.ModLauncherPanel) return null;
			if (parent is ModLauncher.ThemeWindow || parent.IsInGroup("theme_recovery")) return null;
			if (parent is Control control && _pages.TryGetValue(control, out var page)) return page;
		}
		return null;
	}

	private void Added(Node node)
	{
		if (node is Control control && Owner(control) != null) _pending.Add(control);
	}

	internal void CancelHeld()
	{
		foreach (var root in _pages.Keys.ToArray()) Cancel(root);
		void Cancel(Node node)
		{
			if (node is ModLauncher.ThemeWindow || node.IsQueuedForDeletion() || !node.IsInsideTree() ||
				scope == ThemeScope.Game && node is ModLauncher.ModLauncherPanel) return;
			if (node is BaseButton { Disabled: false, ToggleMode: false } button &&
				button.GetDrawMode() is BaseButton.DrawMode.Pressed or BaseButton.DrawMode.HoverPressed)
			{
				bool focused = button.HasFocus();
				button.Disabled = true;
				button.Disabled = false;
				if (focused && !button.HasFocus()) button.GrabFocus();
			}
			foreach (var child in node.GetChildren(true)) Cancel(child);
		}
	}

	private void Scan(Node node)
	{
		if (node is ModLauncher.ThemeWindow || node.IsQueuedForDeletion()) return;
		if (node is Control control) Attach(control);
		foreach (var child in node.GetChildren(true)) Scan(child);
	}

	private void Attach(Control node)
	{
		if (_bound.ContainsKey(node) || node.IsQueuedForDeletion() || Owner(node) is not { } page) return;
		if (!_targets.TryGetValue(node, out var target))
		{
			var role = node switch
			{
				VirtualGrid when scope == ThemeScope.Game => "grid",
				OptionButton => "dropdown", Button => "button",
				RichTextLabel => "rich-text", Label => "label", LineEdit => "input",
				ProgressBar => "progress", ScrollBar => "scrollbar",
				Panel or PanelContainer => "panel", ItemList or BoxContainer or GridContainer => "list",
				_ => null
			};
			if (role == null) return;
			target = new(role, null);
		}
		var binding = new Binding(page, target, node);
		_bound.Add(node, binding);
		if (node is RichTextLabel rich) ReadingTypography.BindSkin(rich, this);
		if (node is BaseButton button)
		{
			// Down and up can both happen between process frames.
			binding.Down = () => { binding.Held = true; Update(node, binding); };
			binding.Up = () => { binding.Held = false; Update(node, binding); };
			button.ButtonDown += binding.Down;
			button.ButtonUp += binding.Up;
		}
		Update(node, binding, true);
	}

	private void Tick()
	{
		if (scope == ThemeScope.Game && _media != AssetResolver.Media)
		{
			Reset();
			_flags.Clear();
			return;
		}
		bool changed = ReadEnvironment();
		if (_pending.Count != 0)
		{
			var pending = _pending.ToArray();
			_pending.Clear();
			foreach (var node in pending)
				if (GodotObject.IsInstanceValid(node) && node.IsInsideTree()) Attach(node);
		}
		foreach (var (node, binding) in _bound)
		{
			if (node.IsQueuedForDeletion()) continue;
			bool expired = false;
			if (_flags.TryGetValue(node, out var flags) && flags.Values.Any(frame => !frame.IsCurrent))
			{
				foreach (var key in flags.Keys.Where(k => !flags[k].IsCurrent).ToArray()) flags.Remove(key);
				if (flags.Count == 0) _flags.Remove(node);
				expired = true;
			}
			if (changed || expired || node is BaseButton || binding.Target.CaptionOf != null)
				Update(node, binding, changed || expired);
		}
	}

	public void Refresh(Control node)
	{
		if (_bound.TryGetValue(node, out var binding)) Update(node, binding, true);
		if (node is TextureButton)
			foreach (var caption in node.GetChildren().OfType<Label>())
				if (_bound.TryGetValue(caption, out var text) && text.Target.CaptionOf == node)
					Update(caption, text, true);
	}

	// Use this around a native page's own restyling, so its latest values become the fallback.
	internal void Restyle(Control node, Action write)
	{
		if (!_bound.TryGetValue(node, out var binding)) { write(); return; }
		binding.Paint.Restore();
		try { write(); }
		finally { Update(node, binding, true); }
	}

	private void Update(Control node, Binding binding, bool silent = false)
	{
		Control owner = binding.Target.CaptionOf ?? node;
		var state = _marks.GetValueOrDefault(owner);
		if (owner is BaseButton button)
		{
			if (button.Disabled || !button.IsVisibleInTree()) binding.Held = false;
			if (button.Disabled) state |= VisualState.Disabled;
			if (button.ToggleMode && button.ButtonPressed) state |= VisualState.Selected;
			if (button.IsHovered()) state |= VisualState.Hover;
			if (binding.Held || !button.ToggleMode &&
				button.GetDrawMode() is BaseButton.DrawMode.Pressed or BaseButton.DrawMode.HoverPressed)
				state |= VisualState.Pressed;
			if (button.HasFocus()) state |= VisualState.Focus;
		}
		state = ThemeCascade.Normalize(state);
		bool visible = node.IsVisibleInTree();
		bool play = !silent && visible && binding.Visible && binding.Style != null;
		binding.Visible = visible;
		if (!silent && binding.State == state) return;
		var active = _flags.TryGetValue(owner, out var flags)
			? flags.Where(f => f.Value.IsCurrent).Select(f => f.Key).ToHashSet(StringComparer.Ordinal) : null;
		if (_lowHealth.Contains(owner)) (active ??= []).Add("low-health");
		var style = _cascade!.Resolve(binding.Page.Key, binding.Target.Role, binding.Target.Id, state, active,
			_preferences.Palette == ReadingPalette.Contrast, _preferences.Motion.Reduced);
		var cue = play && owner == node ? style.EnterSound(binding.State) : null;
		binding.Paint.Apply(style, scope, _language, _preferences, play, binding.Target.Role, binding.Page.Key);
		binding.State = state;
		binding.Style = style;
		if (cue != null && Game.IsInitialized && AssetResolver.Themes.PublicSounds.TryGetValue(cue, out var sound))
		{
			var root = binding.Page.Root;
			if (root.IsQueuedForDeletion()) return;
			var key = (root, sound.Theme);
			if (!_sounds.TryGetValue(key, out var media) || !media.IsActive)
			{
				media?.Dispose();
				_sounds[key] = media = new(root, sound.Theme);
			}
			if (media.PlaySound(sound.Slot)) PlayedCues++;
		}
	}

	private void Unbind(Control node)
	{
		if (!_bound.Remove(node, out var binding)) return;
		if (node is BaseButton button)
		{
			button.ButtonDown -= binding.Down;
			button.ButtonUp -= binding.Up;
		}
		if (node is RichTextLabel rich) ReadingTypography.BindSkin(rich, null);
		binding.Paint.Restore();
	}

	private void Forget(Control node)
	{
		_targets.Remove(node);
		_marks.Remove(node);
		_lowHealth.Remove(node);
		_flags.Remove(node);
	}

	private void Remove(Node node)
	{
		if (node is not Control control) return;
		_pending.Remove(control);
		Unbind(control);
		Forget(control);
		if (!_pages.Remove(control)) return;
		foreach (var key in _sounds.Keys.Where(k => k.Item1 == control).ToArray())
		{
			_sounds[key].Dispose();
			_sounds.Remove(key);
		}
	}

	internal void Reset()
	{
		if (_cascade == null) return;
		Revision++;
		if (_tree != null && GodotObject.IsInstanceValid(_tree))
		{
			_tree.NodeAdded -= Added;
			_tree.ProcessFrame -= Tick;
		}
		_pending.Clear();
		foreach (var node in _bound.Keys.ToArray()) Unbind(node);
		foreach (var media in _sounds.Values) media.Dispose();
		_sounds.Clear();
		_cascade = null;
		_media = null;
	}

	public void Dispose()
	{
		Reset();
		if (_tree != null && GodotObject.IsInstanceValid(_tree)) _tree.NodeRemoved -= Remove;
		_tree = null;
		_pages.Clear();
		_targets.Clear();
		_marks.Clear();
		_lowHealth.Clear();
		_flags.Clear();
		_disposed = true;
	}
}
