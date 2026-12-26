using Game.Application;
using Game.Application.Formatters;
using Game.Core.Model;
using Game.Core.Definitions;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

public partial class JournalPanel : JyPanel
{
    [Export]
    public PackedScene JournalEntryScene { get; set; } = null!;

    private VBoxContainer _entryContainer = null!;
    private Label _emptyLabel = null!;
    private IDisposable? _saveLoadedSubscription;
    private readonly Label _date = new() { Name = "JournalDate", ThemeTypeVariation = JianghuTheme.Heading };
    private readonly ScrollContainer _page = new() { Name = "JournalPage", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
    private readonly Label _body = new() { Name = "JournalBody", AutowrapMode = TextServer.AutowrapMode.WordSmart,
        SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
    private JournalEntry? _selected;
    private Button? _active;
    private Button? _infoButton;
    private InfoPanel? _info;
    private InfoPanel? _tasks;
    private Button? _taskButton;
    private InfoPanel? _challenges;
    private Button? _challengeButton;

    public override void _Ready()
    {
        base._Ready();
        _entryContainer = GetNode<VBoxContainer>("%EntryContainer");
        _emptyLabel = GetNode<Label>("%EmptyLabel");
        var root = GetNode<Control>("ContentRoot");
        var scroll = _entryContainer.GetParent<ScrollContainer>();
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        JianghuBook.Place(scroll, 337, 248, 504, 627);
        JianghuBook.Place(_date, 932, 237, 750, 75);
        JianghuBook.Place(_page, 935, 348, 749, 520);
        JianghuBook.LabelStyle(_emptyLabel);
        _emptyLabel.Text = Game.Ui["ui.journal_panel.text_0002"];
        root.AddChild(_date);
        root.AddChild(_page);
        _page.AddChild(_body);
        JianghuBook.Open(this, "journal", VisualArea.Journal, 882, PaintIndex);
        JianghuBook.Ribbon(root, root.GetNode<Label>("TitleLabel"), () => Game.Ui["ui.journal_panel.text_0001"]);
        if (Game.ContentRepository.Panels.Has(InfoPage.Journal))
        {
            _info = Leaf(root, "Journey");
            _infoButton = InfoPanel.Switch(root, Game.Ui["journal.details"], 336, 155, () => Select(_info.Visible ? null : _info));
        }
        if (Game.Session.Reminders.Enabled)
        {
            _tasks = Leaf(root, "TaskList");
            _taskButton = InfoPanel.Switch(root, Game.Ui["code.journalpanel_0004"], 798, 155, () => Select(_tasks.Visible ? null : _tasks));
            _taskButton.Name = "TaskSwitch";
        }
        Game.OnLanguageChanged(this, () =>
        {
            _emptyLabel.Text = Game.Ui["ui.journal_panel.text_0002"];
            Refresh(false);
        });
        _saveLoadedSubscription = Game.Session.Events.Subscribe<SaveLoadedEvent>(_ => Refresh());
        Refresh();
    }

    public override void _ExitTree()
    {
        _saveLoadedSubscription?.Dispose();
        _saveLoadedSubscription = null;
        base._ExitTree();
    }

    private static InfoPanel Leaf(Control root, string name)
    {
        var leaf = new InfoPanel { Position = new(334, 238), Size = new(1350, 655), Visible = false };
        root.AddChild(leaf);
        leaf.Name = name;
        return leaf;
    }

    private void Select(InfoPanel? selected)
    {
        if (_tasks != null && _taskButton != null)
        {
            _tasks.Visible = selected == _tasks;
            _taskButton.Text = _tasks.Visible ? Game.Ui["code.journalpanel_0003"] : Game.Ui["code.journalpanel_0004"];
        }
        if (_info != null)
        {
            _info.Visible = selected == _info;
            _infoButton!.Text = _info.Visible ? Game.Ui["code.journalpanel_0003"] : Game.Ui["journal.details"];
        }
        _date.Visible = _page.Visible = selected == null && _selected != null;
        if (_challenges != null && _challengeButton != null)
        {
            _challenges.Visible = selected == _challenges;
            _challengeButton.Text = _challenges.Visible ? Game.Ui["code.journalpanel_0003"] : Game.Ui["code.journalpanel_0006"];
        }
        _entryContainer.GetParent<ScrollContainer>().Visible = selected == null;
        _emptyLabel.Visible = selected == null && Game.State.Journal.Entries.Count == 0;
    }

    private void PaintIndex()
    {
        var theme = DefaultVisual.Select(VisualArea.Journal, ReadingTypography.Current, Game.TextLanguage)!;
        foreach (var row in _entryContainer.GetChildren().OfType<Button>())
        {
            UIRoot.Instance.Themes.Restyle(row, () =>
            {
                row.AddThemeColorOverride("font_color", new Color(theme.Ink));
                row.AddThemeColorOverride("font_hover_color", new Color(theme.Accent));
                row.AddThemeColorOverride("font_focus_color", new Color(theme.Accent));
            });
        }
    }

    private void Refresh(bool reset = true)
    {
        if (reset)
        {
            _selected = null;
            _entryContainer.GetParent<ScrollContainer>().ScrollVertical = 0;
        }
        _tasks?.Bind(_ => Game.Session.Reminders.Journal(Game.TextLanguage), reset);
        _info?.Bind(reader => reader.Journal(), reset);
        var rows = new ChallengeFormatter(Game.Session).Journal();
        if (rows.Count != 0 && _challenges == null)
        {
            var root = GetNode<Control>("ContentRoot");
            _challenges = Leaf(root, "ChallengeHistory");
            _challengeButton = InfoPanel.Switch(root, Game.Ui["code.journalpanel_0006"], 567, 155,
                () => Select(_challenges.Visible ? null : _challenges));
            _challengeButton.Name = "ChallengeSwitch";
        }
        if (_challenges != null && _challengeButton != null)
        {
            // Slot replacement discards the old detail, selection and scroll position.
            _challenges.Bind(_ => rows, reset);
            _challengeButton.Visible = rows.Count != 0;
            if (rows.Count == 0 && _challenges.Visible) Select(null);
        }
        _active = null;
        foreach (var child in _entryContainer.GetChildren())
        {
            _entryContainer.RemoveChild(child);
            child.QueueFree();
        }
        var entries = Game.State.Journal.Entries;
        _selected ??= entries.FirstOrDefault();
        foreach (var entry in entries)
        {
            var date = ClockFormatter.FormatLogPrefix(ClockState.Restore(entry.Timestamp), Game.Display);
            var button = new Button
            {
                Text = date + "\n" + entry.Text.Replace('\n', ' '), Alignment = HorizontalAlignment.Left,
                ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                CustomMinimumSize = new(0, 98), ToggleMode = true
            };
            button.AddThemeFontSizeOverride("font_size", 27);
            foreach (var state in new[] { "normal", "focus", "hover" })
                button.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
            void ShowEntry()
            {
                if (button.GetParent() != _entryContainer) return;
                _active?.SetPressedNoSignal(false);
                if (!ReferenceEquals(_selected, entry) || reset) _page.ScrollVertical = 0;
                _selected = entry;
                _active = button;
                button.SetPressedNoSignal(true);
                _date.Text = date;
                _body.Text = entry.Text;
            }
            button.Pressed += ShowEntry;
            _entryContainer.AddChild(button);
            if (ReferenceEquals(entry, _selected)) ShowEntry();
        }
        PaintIndex();
        Select(new[] { _tasks, _info, _challenges }.FirstOrDefault(p => p?.Visible == true));
    }
}
