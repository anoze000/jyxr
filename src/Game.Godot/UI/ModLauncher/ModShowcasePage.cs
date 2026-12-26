using Game.Application.Mods;
using Godot;
using static Game.Godot.UI.ModLauncher.LibraryStyle;

namespace Game.Godot.UI.ModLauncher;

public partial class ModShowcasePage : VBoxContainer
{
	[Export] public PackedScene ModItemCardScene { get; set; } = null!;

	private enum Section { Games, Dlc, Mods }
	private Section _section;
	private Button[] _tabs = [];
	private ThemeRuntime? _themes;

	internal void AttachTheme(ThemeRuntime themes)
	{
		_themes = themes;
		themes.Mount(this, "library");
		themes.Mount(GetNode<ScrollContainer>("%Notice"), "load-error");
		themes.Identify(_search, "input", "library.search");
		themes.Identify(_empty, "label", "library.empty");
		themes.Identify(_order, "list", "library.order");
		foreach (var tab in _tabs) themes.Identify(tab, "tab");
	}
	private VBoxContainer _cards = null!;
	private VBoxContainer _order = null!;
	private LineEdit _search = null!;
	private Label _empty = null!;
	private Label _status = null!;
	private Button _reset = null!;
	private Button _refresh = null!;
	private string _emptyHint = "";
	private IReadOnlyList<ModContext> _mods = [];
	private ModContext? _game;
	private ModLoadoutResolver? _resolver;
	private Dictionary<string, string[]> _orders = new(StringComparer.Ordinal);
	private List<string> _enabled = [];
	private Func<string>? _scanIssue;
	private Func<string>? _message;
	private LauncherText _copy = new(null);
	private string T(string key, params object[] args) => _copy.Get(key, args);
	internal ModContext? SelectedGame => _game;
	internal IReadOnlyList<ModContext> Installed => _mods;

	internal void ShowProvider(string? id)
	{
		var provider = _mods.FirstOrDefault(m => m.ModId == id);
		var section = provider == null ? Section.Mods : Category(provider);
		SelectSection(section);
		if (provider != null)
		{
			_search.Text = provider.ModId;
			RefreshLibrary();
		}
		_tabs[(int)section].GrabFocus();
	}

	public ModLoadout? ResolvedLoadout { get; private set; }
	public string Selection => _game == null ? T("launcher.no_game") : _copy.Listing(_game).Name;
	public event Action? SelectionChanged;
	public event Action? RefreshRequested;

	public override void _Ready()
	{
		_cards = GetNode<VBoxContainer>("%CardList");
		_order = GetNode<VBoxContainer>("%OrderList");
		_empty = GetNode<Label>("%EmptyStateLabel");
		_status = GetNode<Label>("%ValidationLabel");
		_status.MouseFilter = MouseFilterEnum.Pass;
		_status.AddThemeConstantOverride("line_spacing", 0);
		_refresh = GetNode<Button>("%RefreshModsButton");
		_reset = GetNode<Button>("%Reset");
		_search = GetNode<LineEdit>("%Search");
		_tabs = [GetNode<Button>("%Games"), GetNode<Button>("%Dlc"), GetNode<Button>("%Mods")];
		foreach (var section in Enum.GetValues<Section>())
		{
			var tab = _tabs[(int)section];
			tab.Pressed += () => SelectSection(section);
			RuleBelow(tab, () => _section == section);
		}
		foreach (var key in new[] { "%Library", "%Queue" })
			GetNode<PanelContainer>(key).AddThemeStyleboxOverride("panel",
				Box(Colors.Transparent, 2));
		foreach (var key in new[] { "%EmptyStateLabel", "%Summary" })
			GetNode<Label>(key).AddThemeColorOverride("font_color", Muted);
		var heading = GetNode<Label>("%OrderTitle");
		Heading(heading);
		heading.AddThemeColorOverride("font_color", Text);
		RuleBelow(GetNode<Control>("%SortHeader"));
		GetNode<HSeparator>("%SummaryLine").AddThemeStyleboxOverride("separator", Box(Rule));
		RuleBelow(GetNode<Control>("%SummaryLine"));
		_search.AddThemeStyleboxOverride("normal", Box(new Color("0f202890"), 4));
		_search.AddThemeStyleboxOverride("focus", Box(Colors.Transparent, 0, Jade));
		_search.AddThemeColorOverride("font_placeholder_color", Muted);
		_search.TextChanged += _ => RefreshLibrary();
		Link(_refresh, 21);
		Link(_reset);
		_refresh.Pressed += () => RefreshRequested?.Invoke();
		_reset.Pressed += () => { _enabled.Clear(); ResolveAndRefresh(); };
	}

	public void SetEmptyStateMessage(string text) => _emptyHint = text;
	public void SetRefreshButtonText(string text) => _refresh.Text = text;
	internal void ShowLoadError(Func<string> message) => ShowMessage(message, true);

	internal void ShowMessage(Func<string> message, bool isError)
	{
		_message = message;
		_status.Text = _status.TooltipText = message();
		void Paint() => _status.AddThemeColorOverride("font_color", isError ? new Color("ffb494") : Jade);
		if (_themes == null) Paint();
		else _themes.Restyle(_status, Paint);
		GetNode<ScrollContainer>("%Notice").ScrollVertical = 0;
	}

	internal void SetLanguage(LauncherText copy)
	{
		_copy = copy;
		_search.PlaceholderText = T("ui.mod_showcase_page.placeholder_text_0001");
		_reset.Text = T("ui.mod_showcase_page.text_0006");
		_reset.TooltipText = T("ui.mod_showcase_page.text_0007");
	}

	internal void RefreshLabels()
	{
		RefreshLibrary();
		RefreshOrder();
		if (_message != null) _status.Text = _status.TooltipText = _message();
	}

	internal void Configure(IReadOnlyList<ModContext> mods, LauncherSettingsRecord settings, Func<string>? issue = null)
	{
		if (_game == null)
			_orders = settings.GetOrders();
		else
			_orders[_game.ModId] = _enabled.ToArray();
		var previous = _game?.ModId ?? settings.PrimaryModId;
		_mods = mods;
		_resolver = null;
		try { _resolver = new ModLoadoutResolver(mods); }
		catch (InvalidOperationException error) { issue = () => _copy.Failure(error, "launcher.invalid"); }
		var games = mods.Where(m => m.Manifest.Type == ModType.Game).ToList();
		_game = games.Find(m => m.ModId == previous) ?? games.FirstOrDefault();
		_scanIssue = _game != null && previous != null && previous != _game.ModId
			? () => T("launcher.gone", previous) + " " + issue?.Invoke() : issue;
		RestoreSelection();
	}

	private void RestoreSelection()
	{
		var saved = _game != null ? _orders.GetValueOrDefault(_game.ModId) ?? [] : [];
		_enabled = saved.Where(id => _mods.Any(m => m.Manifest.Type == ModType.Addon && m.ModId == id))
			.Distinct(StringComparer.Ordinal).ToList();
		var missing = saved.Except(_enabled).ToList();
		ResolveAndRefresh(missing.Count > 0 ? () => T("launcher.missing", string.Join(T("launcher.separator"), missing)) : null);
	}

	private void SelectSection(Section section)
	{
		_section = section;
		_search.Text = "";
		GetNode<ScrollContainer>("%CardsScroll").ScrollVertical = 0;
		RefreshLibrary();
	}

	private Section Category(ModContext mod) => mod.Manifest.Type == ModType.Game ? Section.Games
		: _game?.Manifest.OfficialAddons?.Contains(mod.ModId) == true ? Section.Dlc : Section.Mods;

	internal string CategoryName(ModContext mod) => Kind(Category(mod));

	private string Kind(Section section) => section switch
	{
		Section.Games => T("ui.mod_showcase_page.text_0001"), Section.Dlc => T("ui.mod_showcase_page.text_0002"),
		_ => T("ui.mod_showcase_page.text_0003")
	};

	private void RefreshLibrary()
	{
		Clear(_cards, _empty);
		foreach (var tab in Enum.GetValues<Section>())
		{
			var button = _tabs[(int)tab];
			button.Text = Kind(tab);
			button.TooltipText = $"{Kind(tab)}  ·  {_mods.Count(m => Category(m) == tab)}\n" +
				T(tab == Section.Games ? "code.modshowcasepage_0009" : tab == Section.Dlc ?
					"code.modshowcasepage_0010" : "code.modshowcasepage_0011");
			void Style()
			{
				Link(button, _copy.Language == "en" ? 23 : 30, tab == _section);
				Heading(button);
				button.QueueRedraw();
			}
			if (_themes == null) Style();
			else
			{
				_themes.Restyle(button, Style);
				_themes.Mark(button, Content.Themes.VisualState.Selected, tab == _section);
			}
		}
		var query = _search.Text.Trim();
		bool Match(ModContext mod) => $"{mod.Manifest.Name} {_copy.Listing(mod).Name} {mod.Manifest.Author} {mod.ModId}"
			.Contains(query, StringComparison.OrdinalIgnoreCase);
		foreach (var mod in _mods.Where(m => Category(m) == _section && Match(m))
			.OrderByDescending(m => m == _game).ThenBy(m => m.Manifest.Name, StringComparer.Ordinal))
		{
			var card = ModItemCardScene.Instantiate<ModItemCard>();
			_cards.AddChild(card);
			var toggle = card.GetNode<Button>("%Toggle");
			var scroll = GetNode<ScrollContainer>("%CardsScroll");
			toggle.FocusEntered += () => Reveal(scroll, toggle);
			card.Configure(_copy, mod, Kind(_section), mod == _game || _enabled.Contains(mod.ModId), () =>
			{
				if (card.GetParent() != _cards || _game == null && mod.Manifest.Type == ModType.Addon) return;
				bool restore = toggle.HasFocus();
				Toggle(mod);
				if (!restore) return;
				var next = _cards.GetChildren().OfType<ModItemCard>().FirstOrDefault(c => c.Package == mod);
				if (next?.GetNode<Button>("%Toggle") is { Disabled: false } button) button.GrabFocus();
				else _tabs[(int)_section].GrabFocus();
			});
			if (_game == null && mod.Manifest.Type == ModType.Addon)
			{
				toggle.Disabled = true;
				toggle.TooltipText = T("launcher.install");
			}
		}
		_empty.Visible = _cards.GetChildCount() == 1;
		_empty.Text = _mods.Count == 0 || _game == null && _section == Section.Games ? _emptyHint : query.Length > 0 ? T("code.modshowcasepage_0013")
			: _section == Section.Games ? T("code.modshowcasepage_0014")
			: _section == Section.Dlc ? T("code.modshowcasepage_0015")
			: T("code.modshowcasepage_0016");
	}

	private static void Reveal(ScrollContainer scroll, Control target)
	{
		// Rescanning or sorting can replace the entire list before the deferred layout runs.
		Callable.From(() =>
		{
			if (IsInstanceValid(scroll) && scroll.IsInsideTree() && IsInstanceValid(target) &&
				scroll.IsAncestorOf(target) && target.HasFocus()) scroll.EnsureControlVisible(target);
		}).CallDeferred();
	}

	private void Toggle(ModContext mod)
	{
		if (mod.Manifest.Type == ModType.Game)
		{
			if (_game != null) _orders[_game.ModId] = _enabled.ToArray();
			GetNode<ScrollContainer>("%CardsScroll").ScrollVertical = 0;
			_game = mod;
			RestoreSelection();
			return;
		}
		if (!_enabled.Contains(mod.ModId))
		{
			_enabled.Add(mod.ModId);
			ResolveAndRefresh();
			return;
		}
		var removed = new HashSet<string>(StringComparer.Ordinal) { mod.ModId };
		// Also works for an invalid combination whose dependencies aren't sorted yet.
		int previous;
		do
		{
			previous = removed.Count;
			foreach (var item in _mods)
				if (_enabled.Contains(item.ModId) && item.Manifest.ResolvedDependencies.Any(removed.Contains))
					removed.Add(item.ModId);
		} while (removed.Count > previous);
		_enabled.RemoveAll(removed.Contains);
		ResolveAndRefresh(removed.Count > 1 ? () => T("launcher.disabled", string.Join(T("launcher.separator"), removed)) : null);
	}

	private void ResolveAndRefresh(Func<string>? note = null)
	{
		ResolvedLoadout = null;
		Func<string>? error = null, autoEnabled = null;
		if (_resolver == null) error = _scanIssue;
		else if (_game == null) error = () => T("launcher.install");
		else
		{
			try
			{
				var loadout = _resolver.Resolve(_game.ModId, _enabled);
				loadout.ValidateClientVersion(GameRuntimeBootstrap.ClientVersion);
				ResolvedLoadout = loadout;
				var added = loadout.AddonMods.Where(m => !_enabled.Contains(m.ModId)).ToArray();
				if (added.Length > 0) autoEnabled = () => T("launcher.enabled", string.Join(T("launcher.separator"), added.Select(m => _copy.Listing(m).Name)));
				_enabled = loadout.AddonMods.Select(m => m.ModId).ToList();
			}
			catch (Exception e) { error = () => ModDiagnostic.From(e) is { } issue ? _copy.Explain(issue) : T("launcher.invalid"); }
		}
		RefreshLibrary();
		RefreshOrder();
		ShowMessage(() =>
		{
			var messages = new[] { error?.Invoke(), _scanIssue?.Invoke(), note?.Invoke(), autoEnabled?.Invoke(),
				string.Join("  ", ResolvedLoadout?.Capabilities.OptionalIssues.Select(_copy.Explain) ?? []) }
				.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().ToArray();
			return messages.Length == 0 ? T("launcher.available") : string.Join("  ", messages);
		}, error != null || _scanIssue != null);
		SelectionChanged?.Invoke();
	}

	private void RefreshOrder()
	{
		Clear(_order);
		GetNode<PanelContainer>("%Queue").Visible = _game != null;
		if (_game == null) return;
		_reset.Disabled = _enabled.Count == 0;
		void AddRow(ModContext mod, int index)
		{
			var row = new LoadOrderRow();
			_order.AddChild(row);
			row.Setup(_copy, mod, index, Kind(Category(mod)), CanMove,
				(from, to) => { if (row.GetParent() == _order) MoveAddon(from, to); },
				() => { if (row.GetParent() == _order) Toggle(mod); });
		}
		AddRow(_game, -1);
		for (int i = 0; i < _enabled.Count; i++)
			AddRow(_mods.First(m => m.ModId == _enabled[i]), i);
		if (_enabled.Count == 0)
		{
			var hint = Caption(T("launcher.no_addons"), 24, Muted);
			hint.HorizontalAlignment = HorizontalAlignment.Center;
			hint.CustomMinimumSize = new Vector2(0, 58);
			_order.AddChild(hint);
		}
		var official = _enabled.Count(id => _game.Manifest.OfficialAddons?.Contains(id) == true);
		GetNode<Label>("%Summary").Text =
			T("code.modshowcasepage_0024", official, _enabled.Count - official);
		GetNode<Label>("%OrderTitle").Text = ResolvedLoadout == null ? T("code.modshowcasepage_0025") : T("code.modshowcasepage_0026");
	}

	private bool CanMove(int from, int to) => from != to && ResolvedLoadout != null &&
		_resolver!.CanMove(ResolvedLoadout.AddonMods, from, to);

	private void MoveAddon(int from, int to)
	{
		if (!CanMove(from, to)) return;
		var id = _enabled[from];
		_enabled.RemoveAt(from);
		_enabled.Insert(to, id);
		ResolveAndRefresh();
		var row = _order.GetChild<LoadOrderRow>(_enabled.IndexOf(id) + 1);
		row.GrabFocus();
		Reveal(GetNode<ScrollContainer>("%OrderScroll"), row);
	}

	private static void Clear(Node container, Node? keep = null)
	{
		foreach (var child in container.GetChildren())
		{
			if (child == keep) continue;
			container.RemoveChild(child);
			child.QueueFree();
		}
	}
}
