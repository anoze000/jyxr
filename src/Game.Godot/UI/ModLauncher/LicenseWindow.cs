using System.Text;
using Game.Application.Mods;
using Godot;
using static Game.Godot.UI.ModLauncher.LibraryStyle;

namespace Game.Godot.UI.ModLauncher;

// Text comes from separate authorities. Neither the catalog nor any package can replace engine notices.
internal sealed partial class LicenseWindow : Window
{
	private readonly List<(string Title, Func<string> Read)> _pages = [];
	private readonly List<Button> _tabs = [];
	private readonly ItemList _list = new()
	{
		Name = "Documents", MaxColumns = 1, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
		SizeFlagsStretchRatio = 0.43f, AutoHeight = false
	};
	private readonly RichTextLabel _body = new()
	{
		Name = "Document", BbcodeEnabled = false, ShortcutKeysEnabled = true, SelectionEnabled = true, ContextMenuEnabled = false,
		FocusMode = Control.FocusModeEnum.All, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
		AutowrapMode = TextServer.AutowrapMode.WordSmart
	};
	private LauncherText _copy = null!;
	private ModShowcasePage _library = null!;
	private string T(string key, params object[] args) => _copy.Get("legal." + key, args);

	internal void Open(LauncherText copy, ModShowcasePage library)
	{
		_copy = copy;
		_library = library;
		Title = T("title");
		CloseRequested += CloseView;
		var paper = new PanelContainer();
		paper.AddThemeStyleboxOverride("panel", Box(Ink, 26, Rule));
		AddChild(paper);
		paper.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		var stack = new VBoxContainer();
		stack.AddThemeConstantOverride("separation", 18);
		paper.AddChild(stack);
		var header = new HBoxContainer();
		header.AddThemeConstantOverride("separation", 16);
		stack.AddChild(header);
		var heading = Caption(Title, 34, Gold);
		Heading(heading);
		heading.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		header.AddChild(heading);
		foreach (string id in new[] { "engine", "components", "fonts", "content" })
		{
			var button = ActionButton(T(id), () => Choose(id));
			button.Name = id;
			_tabs.Add(button);
			header.AddChild(button);
		}
		var back = ActionButton(T("close"), CloseView, 104);
		back.Name = "Back";
		header.AddChild(back);
		var panels = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		panels.AddThemeConstantOverride("separation", 18);
		stack.AddChild(panels);
		panels.AddChild(_list);
		_list.AddThemeFontSizeOverride("font_size", 22);
		_list.AddThemeStyleboxOverride("panel", Box(Page, 12));
		foreach (var state in new[] { "selected", "selected_focus" })
			_list.AddThemeStyleboxOverride(state, Box(new Color("403627"), 6, Gold));
		_list.AddThemeColorOverride("font_color", Text);
		_list.AddThemeColorOverride("font_selected_color", Gold);
		_list.AddThemeConstantOverride("v_separation", 18);
		_list.ItemSelected += i => ReadPage((int)i);
		panels.AddChild(_body);
		_body.AddThemeColorOverride("default_color", Text);
		_body.AddThemeFontSizeOverride("normal_font_size", 22);
		_body.AddThemeStyleboxOverride("normal", Box(Page, 18));
		_body.AddThemeConstantOverride("line_separation", 6);
		Choose("engine");
		ReadingWindowLayout.Open(this, new(1280, 780));
		_list.GrabFocus();
	}

	private void Add(string name, Func<string> read)
	{
		int index = _list.AddItem(name);
		_list.SetItemTooltip(index, name);
		_pages.Add((name, read));
	}

	private void Choose(string id)
	{
		foreach (var b in _tabs) ButtonStyle(b, b.Name == id, 22);
		_list.Clear();
		_pages.Clear();
		switch (id)
		{
			case "engine":
				Add("JYXR", () => T("about", GameRuntimeBootstrap.ClientVersion, ModLauncherPanel.ClientAuthor));
				Add("GNU GPLv3", () => Embedded("Legal.GPL-3.0.txt"));
				break;
			case "components":
				Add("Godot Engine", Engine.GetLicenseText);
				Add(T("godot"), GodotCredits);
				Add(T("third"), GodotLicenses);
				Add(".NET  ·  MIT", () => Embedded("Legal.DotNet.txt"));
				Add("Parlot  ·  BSD-3-Clause", () => Embedded("Legal.Parlot.txt"));
				break;
			case "fonts":
				foreach (var (name, sub) in new[] { ("Noto Sans CJK SC", ""), ("Noto Serif CJK SC", "Serif."),
					("LXGW WenKai", "Kai."), ("Ma Shan Zheng", "Brush.") })
				{
					string prefix = "enginefreerpg.Resources.Fonts.Bundled." + sub;
					Add(name, () => Embedded(prefix + "NOTICE.txt") + "\n\n" + Embedded(prefix + "OFL.txt"));
				}
				break;
			case "content":
				foreach (var mod in _library.Installed.OrderByDescending(m => m == _library.SelectedGame))
					Add(_library.CategoryName(mod) + "  /  " + _copy.Listing(mod).Name, () => Package(mod));
				break;
		}
		if (_pages.Count == 0) _body.Text = _copy.Get("launcher.no_game");
		else
		{
			_list.Select(0);
			_list.EnsureCurrentIsVisible();
			ReadPage(0);
		}
	}

	private void ReadPage(int index)
	{
		var page = _pages[index];
		_body.Text = page.Title + "\n\n" + page.Read();
		_body.ScrollToLine(0);
	}

	private string Package(ModContext mod)
	{
		var m = mod.Manifest;
		var terms = _copy.Notice(mod);
		var lines = new List<string> { $"{m.Id}   /   {m.Version}   {m.Author}", _copy.Summary(terms) };
		if (terms.Source is NoticeSource.Companion or NoticeSource.Package)
			lines.Add(T(terms.Source == NoticeSource.Companion ? "local" : "package") + "  " + terms.Copyright);
		foreach (bool credits in new[] { false, true })
		{
			var file = credits ? terms.CreditsFile : terms.LicenseFile;
			if (file != null) lines.Add(T(credits ? "credits" : "license") + "\n" +
				(terms.ReadAttachment(mod, credits) ?? T("missing", file)));
		}
		return string.Join("\n\n", lines);
	}

	private string Embedded(string path)
	{
		using var file = typeof(LicenseWindow).Assembly.GetManifestResourceStream(path);
		if (file == null) return T("missing", path);
		using var reader = new StreamReader(file);
		return reader.ReadToEnd();
	}

	private static string GodotCredits()
	{
		var text = new StringBuilder();
		foreach (var item in Engine.GetCopyrightInfo())
		{
			text.AppendLine(item["name"].AsString());
			foreach (var value in item["parts"].AsGodotArray())
			{
				var part = value.AsGodotDictionary();
				text.AppendLine(part["license"].AsString());
				text.AppendLine(string.Join("\n", part["copyright"].AsStringArray()));
				text.AppendLine(string.Join(", ", part["files"].AsStringArray()));
			}
			text.AppendLine();
		}
		return text.ToString();
	}

	private static string GodotLicenses()
	{
		var text = new StringBuilder();
		foreach (var pair in Engine.GetLicenseInfo())
			text.AppendLine(pair.Key.AsString()).AppendLine(pair.Value.AsString()).AppendLine();
		return text.ToString();
	}

	public override void _Input(InputEvent input)
	{
		if (!input.IsActionPressed("ui_cancel")) return;
		SetInputAsHandled();
		CloseView();
	}

	private void CloseView()
	{
		Hide();
		QueueFree();
	}
}
