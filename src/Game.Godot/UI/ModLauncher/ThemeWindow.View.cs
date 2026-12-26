using Game.Application;
using Game.Application.Mods;
using Game.Content.Themes;
using Game.Godot.Resources;
using Godot;
using static Game.Godot.UI.ModLauncher.LibraryStyle;

namespace Game.Godot.UI.ModLauncher;

internal sealed partial class ThemeWindow
{
	private sealed record Entry(string Key, string? Owner, string? Reason);
	private readonly List<Entry> _rows = [];
	private readonly ItemList _list = new()
	{
		Name = "Offers", SizeFlagsVertical = Control.SizeFlags.ExpandFill,
		SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = 0.78f,
		AutoHeight = false, MaxColumns = 1, AllowReselect = true
	};
	private Button _frontTab = null!, _gameTab = null!, _apply = null!, _reset = null!,
		_cancel = null!, _close = null!, _mods = null!, _import = null!;
	private readonly Label _state = Line("State", 21, Jade);
	private readonly Label _source = Line("Source", 20, Text);
	private readonly Label _reason = Line("Reason", 21, Jade);
	private readonly Label _message = Line("Message", 20, Muted);
	private readonly Label _caption = Line("PreviewTitle", 20, Gold);
	private readonly Label _sample = Line("Sample", 26, Text);
	private readonly Label _example = Line("Example", 24, Gold);
	private readonly TextureRect _image = new()
	{
		Name = "Artwork", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
		StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
	};
	private readonly PanelContainer _preview = new()
	{
		Name = "Preview", ClipContents = true, CustomMinimumSize = new(0, 202)
	};

	private static Label Line(string name, int size, Color color)
	{
		var label = Caption("", size, color);
		label.Name = name;
		label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		return label;
	}

	private void Build()
	{
		Title = T("title");
		CloseRequested += Finish;
		var paper = new PanelContainer { Name = "Paper" };
		paper.AddThemeStyleboxOverride("panel", Box(Ink, 28, Rule));
		AddChild(paper);
		paper.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		var stack = new VBoxContainer();
		stack.AddThemeConstantOverride("separation", 12);
		paper.AddChild(stack);
		HBoxContainer Row()
		{
			var row = new HBoxContainer();
			row.AddThemeConstantOverride("separation", 12);
			stack.AddChild(row);
			return row;
		}
		Button Add(Container bar, string name, string key, Action action, bool primary = false)
		{
			var button = ActionButton(T(key), action);
			button.Name = name;
			ButtonStyle(button, primary, 21);
			bar.AddChild(button);
			return button;
		}
		var header = Row();
		header.CustomMinimumSize = new(0, 76);
		var heading = Caption(Title, 34, Gold);
		Heading(heading);
		header.AddChild(heading);
		RuleBelow(header);
		var game = Caption(_target == null ? "" : _copy.Listing(_target).Name, 22, Muted);
		game.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		game.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		game.TooltipText = game.Text;
		header.AddChild(game);
		_frontTab = Add(header, "Front", "front", () => ChooseScope(false));
		_gameTab = Add(header, "Game", "game", () => ChooseScope(true));
		_frontTab.Visible = _gameTab.Visible = _library != null;
		_gameTab.Disabled = _target == null;
		Add(header, "Refresh", "refresh", () => ChooseScope(_game));
		stack.AddChild(_state);
		_state.MaxLinesVisible = 3;
		var body = Row();
		body.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
		body.AddChild(_list);
		_list.AddThemeFontSizeOverride("font_size", 22);
		_list.AddThemeStyleboxOverride("panel", Box(Page, 12));
		_list.AddThemeStyleboxOverride("selected", Box(new Color("403627"), 6, Gold));
		_list.AddThemeStyleboxOverride("selected_focus", Box(new Color("403627"), 6, Gold));
		_list.AddThemeColorOverride("font_color", Text);
		_list.AddThemeColorOverride("font_selected_color", Gold);
		_list.AddThemeConstantOverride("v_separation", 16);
		_list.ItemSelected += i => Inspect((int)i);
		var scroll = new ScrollContainer
		{
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FocusMode = Control.FocusModeEnum.All
		};
		body.AddChild(scroll);
		var details = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		details.AddThemeConstantOverride("separation", 10);
		scroll.AddChild(details);
		details.AddChild(_caption);
		details.AddChild(_preview);
		_preview.AddChild(_image);
		var text = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
		_preview.AddChild(text);
		_sample.HorizontalAlignment = _example.HorizontalAlignment = HorizontalAlignment.Center;
		_example.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
		_example.AutowrapMode = TextServer.AutowrapMode.Off;
		text.AddChild(_sample);
		text.AddChild(_example);
		details.AddChild(_source);
		details.AddChild(_reason);
		var controls = new HFlowContainer { Alignment = FlowContainer.AlignmentMode.End };
		controls.AddThemeConstantOverride("h_separation", 10);
		controls.AddThemeConstantOverride("v_separation", 6);
		stack.AddChild(controls);
		_import = Add(controls, "Import", "import", Pick);
		_mods = Add(controls, "Mods", "mods", ManageMods);
		controls.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
		_cancel = Add(controls, "CancelPending", "cancel", CancelPending);
		_reset = Add(controls, "Reset", "reset", () => Change(true));
		_apply = Add(controls, "Apply", "apply", () => Change(), true);
		var footer = Row();
		_message.MaxLinesVisible = 3;
		footer.AddChild(_message);
		_close = Add(footer, "Close", "back", Finish);
	}

	private void SetScope()
	{
		ButtonStyle(_frontTab, !_game, 21);
		ButtonStyle(_gameTab, _game, 21);
		_list.Clear();
		_rows.Clear();
		_state.Text = T("loading");
		_source.Text = _reason.Text = _caption.Text = "";
		_preview.Visible = false;
		_image.Texture = null;
		_apply.Disabled = _reset.Disabled = _import.Disabled = true;
		_cancel.Visible = false;
		Notice(T("hint"));
	}

	private void Notice(string message, bool error = false)
	{
		_message.Text = _message.TooltipText = message;
		_message.AddThemeColorOverride("font_color", error ? new Color("ffb494") : Muted);
	}

	private void Problem(string message)
	{
		SetScope();
		_state.Text = T("unavailable");
		Notice(message, true);
	}

	private static string? Provider(string key) =>
		key.Split(':') is ["simple" or "advanced", var owner, _] ? owner : null;

	private string NameOf(string key) => key switch
	{
		ThemePolicy.Original => T("original"),
		ThemePreference.Follow => T("follow"),
		_ => key.Split(':')[^1]
	};


	private string Origin(string? owner, string key)
	{
		if (owner == null) return T(key == ThemePolicy.Original ? "system" : "local");
		var mod = (_library?.Installed ?? _loadout!.ModsInLoadOrder).FirstOrDefault(m => m.ModId == owner);
		if (mod == null) return owner;
		var kind = owner == _target?.ModId ? "0001" : _target?.Manifest.OfficialAddons?.Contains(owner) == true ? "0002" : "0003";
		return _copy.Get("ui.mod_showcase_page.text_" + kind) + "  ·  " + _copy.Listing(mod).Name + "  /  " + owner;
	}

	private void Display(string? preferred = null)
	{
		var session = _selection!;
		var choices = session.Choices;
		var policy = choices.Policy;
		var pending = session.Pending;
		var planned = pending == ThemePreference.Follow ? choices.Resolve(null).Effective.Key : pending;
		string Identify(string key) => Provider(key) is { } owner ? $"{NameOf(key)} ({owner})" :
			key.StartsWith("local:", StringComparison.Ordinal) ? $"{NameOf(key)} ({T("local")})" : NameOf(key);
		var state = new List<string>
		{
			T(session.Planning ? "startup" : "current", Identify(session.Effective.Key)),
			T(policy.Mode switch { ThemeMode.Forced => "forced", ThemeMode.Limited => "limited", _ => "free" })
		};
		if (_game) state.Add(T("default", Identify(policy.Default)));
		if (session.Preference.Selected is { } saved && saved != session.Effective.Key) state.Add(T("saved", Identify(saved)));
		if (pending != null) state.Add(T(pending != ThemePreference.Follow && !choices.CanSelect(pending) ?
			"waiting" : session.RestartRequired ? "restart" : "next", Identify(pending)));
		_state.Text = _state.TooltipText = string.Join("    ·    ", state);
		_list.Clear();
		_rows.Clear();
		var known = new HashSet<string>(StringComparer.Ordinal);
		void Append(string key, string? owner, string? reason = null, string? tag = null)
		{
			if (!known.Add(key)) return;
			_rows.Add(new(key, owner, reason));
			var status = new List<string>();
			if (key == session.Effective.Key) status.Add(T(session.Planning ? "plan" : "mark"));
			if (key == planned) status.Add(T("pending"));
			if (tag != null) status.Add(tag);
			string name = key.StartsWith("package:", StringComparison.Ordinal) ? NameOf(key) : Identify(key);
			var index = _list.AddItem(status.Count == 0 ? name : $"{name}   ·   {string.Join(" / ", status)}");
			_list.SetItemMetadata(index, key);
			_list.SetItemTooltip(index, key);
			if (reason != null) _list.SetItemCustomFgColor(index, Muted);
		}
		foreach (var item in choices.Available)
		{
			bool limited = !policy.Permits(item.Key);
			var reason = policy.Mode == ThemeMode.Forced ? T("locked", Identify(policy.Default)) : limited ? T("excluded") : null;
			Append(item.Key, item.Owner, reason, limited ? T("filtered") : null);
		}
		foreach (var key in choices.Issues.Keys) Append(key, Provider(key), T("broken"), T("unavailable"));
		foreach (var key in new[] { session.Effective.Key, session.Preference.Selected, pending, policy.Default })
			if (key != null && key != ThemePreference.Follow)
				Append(key, Provider(key), T("missing"), T("unavailable"));
		if (_game && _library != null)
			foreach (var entry in InactiveThemeProvider.Inspect(_library.Installed, _loadout!, GameRuntimeBootstrap.ClientVersion))
				Append("package:" + entry.Package.ModId, entry.Package.ModId,
					T(entry.Compatible ? "disabled" : "incompatible"), T("off"));
		_cancel.Visible = pending != null;
		_cancel.Disabled = _reset.Disabled = _import.Disabled = _readOnly;
		Notice(T(_readOnly ? "activeonly" : "hint"), _readOnly);
		var target = preferred is null or ThemePreference.Follow ? planned ?? session.Effective.Key : preferred;
		int index = _rows.FindIndex(x => x.Key == target);
		if (index < 0) index = _rows.FindIndex(x => x.Key == session.Effective.Key);
		_list.Select(index);
		_list.EnsureCurrentIsVisible();
		Inspect(index);
	}

	private void Inspect(int index)
	{
		if (_selection == null || index < 0 || index >= _rows.Count) return;
		var entry = _rows[index];
		var choices = _selection.Choices;
		_problemOwner = entry.Owner;
		_apply.Disabled = _readOnly || entry.Reason != null || !choices.CanSelect(entry.Key);
		var offer = choices.Find(entry.Key);
		var type = offer?.Layout != null ? T("advanced") : offer?.Style != null ? T("simple") : null;
		_source.Text = T("source", Origin(entry.Owner, entry.Key)) + "\n" +
			(type == null ? "" : type + "  ·  ") + entry.Key;
		_reason.Text = entry.Reason ?? T(_readOnly ? "activeonly" : "eligible");
		_reason.AddThemeColorOverride("font_color", _apply.Disabled ? Gold : Jade);
		try { Preview(offer); }
		catch (Exception e) { _logger.Warning(e.Message); Preview(null); }
	}

	private void Preview(ThemeOffer? offer)
	{
		_preview.Visible = true;
		_image.Texture = offer?.Layout == null ? null :
			AssetResolver.ThemeThumbnail(_selection!.Choices, offer.Key, _previewLocale ?? _copy.Language);
		_caption.Text = T(offer?.Layout == null ? "sample" : "art");
		bool sample = offer is { Layout: null };
		_image.Visible = _image.Texture != null;
		_sample.Visible = !_image.Visible;
		_sample.Text = T(sample ? "line" : "blank");
		_example.Visible = sample;
		_example.Text = T("go");
		var cascade = sample && offer!.Style != null ? new ThemeCascade(offer.Style) : null;
		string page = _game ? "dialogue" : "launcher";
		var label = _game ? cascade?.Resolve(page, "rich-text", "dialogue.body") :
			cascade?.Resolve(page, "label", "launcher.brand");
		var button = cascade?.Resolve(page, "button", _game ? "dialogue.skip" : "launcher.start");
		static Color Paint(ControlStyle? style, string field, Color fallback) =>
			style?.Text(field) is { } value ? Color.FromHtml(value) : fallback;
		_preview.AddThemeStyleboxOverride("panel", Box(Paint(cascade?.Resolve(page, "panel"), "background", Page), 12));
		_sample.AddThemeColorOverride("font_color", Paint(label, "textColor", Text));
		_sample.AddThemeFontSizeOverride("font_size", Math.Min(label?.Number("fontSize") ?? 28, 42));
		_example.AddThemeColorOverride("font_color", Paint(button, "textColor", Ink));
		_example.AddThemeFontSizeOverride("font_size", Math.Min(button?.Number("fontSize") ?? 23, 38));
		_example.AddThemeStyleboxOverride("normal", Box(Paint(button, "background", Gold), 8));
	}
}
