using Game.Application;
using Game.Application.Formatters;
using Godot;

namespace Game.Godot.UI;

public sealed record DetailPanelAction(
	string Label,
	bool IsEnabled,
	Func<Task> ExecuteAsync,
	bool CloseAfterExecute = true,
	string? DisabledReason = null);

public sealed record DetailPanelContent(
	string Title,
	string Category,
	Texture2D? Icon,
	string BbCode,
	Color TitleColor,
	DetailPanelAction? Action = null,
	Func<InfoPanelFormatter, IReadOnlyList<InfoRow>>? ReadInfo = null);

public partial class DetailPanel : JyPanel
{
	private TextureRect _iconRect = null!;
	private Label _titleLabel = null!;
	private Label _categoryLabel = null!;
	private RichTextLabel _contentLabel = null!;
	private Button _actionButton = null!;

	private DetailPanelContent? _content;
	private InfoPanel? _info;
	private Button? _switch;
	private Game.StateOwner _owner;
	private Func<bool>? _current;
	private bool _running;

	public override void _Ready()
	{
		base._Ready();
		_iconRect = GetNode<TextureRect>("%IconRect");
		_iconRect.Texture = null;
		_titleLabel = GetNode<Label>("%TitleLabel");
		_categoryLabel = GetNode<Label>("%CategoryLabel");
		_contentLabel = GetNode<RichTextLabel>("%ContentLabel");
		_actionButton = GetNode<Button>("%ActionButton");
		_actionButton.Pressed += OnActionButtonPressed;
		var root = GetNode<Control>("ContentRoot");
		JianghuBook.LabelStyle(_titleLabel, true);
		JianghuBook.LabelStyle(_categoryLabel);
		JianghuBook.TextStyle(_contentLabel);
		JianghuBook.ActionStyle(_actionButton, 37);
		JianghuBook.Place(_actionButton, 950, 817, 430, 90);
		_titleLabel.MaxLinesVisible = 2;
		_titleLabel.AddThemeConstantOverride("line_spacing", 3);
		_categoryLabel.AddThemeFontSizeOverride("font_size", 31);
		_categoryLabel.AddThemeConstantOverride("line_spacing", 3);
		_titleLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		var content = root.GetNode<Panel>("ContentPanel");
		content.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
		JianghuBook.Place(content, 755, 173, 937, 604);
		var ribbon = new Label { Name = "DetailTitle" };
		root.AddChild(ribbon);
		JianghuBook.Open(this, "detail", Presentation.Reading.VisualArea.Item, 720, () =>
		{
			if (_content != null) SetBody(_content);
		});
		JianghuBook.Ribbon(root, ribbon, () => Game.Ui["book.detail"]);
		JianghuBook.Place(_titleLabel, 305, 472, 391, 142);
		JianghuBook.Place(_categoryLabel, 305, 637, 391, 112);
		JianghuBook.Place(root.GetNode<Panel>("IconPanel"), 380, 206, 242, 242);
		Game.OnLanguageChanged(this, QueueFree);
		Refresh();
	}

	public void Configure(DetailPanelContent content)
	{
		ArgumentNullException.ThrowIfNull(content);
		_owner = Game.CaptureOwner();
		_content = content;
		Refresh();
	}

	private void Refresh()
	{
		if (!IsInsideTree() || _content is null)
		{
			return;
		}

		_iconRect.Texture = _content.Icon;
		_titleLabel.Text = _content.Title;
		_categoryLabel.Text = _content.Category;
		_current = JianghuBook.Capture(this);
		_titleLabel.TooltipText = _content.Title;
		SetBody(_content);
		var scroll = _contentLabel.GetParent<ScrollContainer>();
		if (_info != null)
		{
			_info.Hide();
			_switch!.Hide();
			scroll.Show();
		}
		if (_content.ReadInfo is { } read)
		{
			if (_info == null)
			{
				_info = new InfoPanel { Visible = false };
				var margin = scroll.GetParent<MarginContainer>();
				margin.AddChild(_info);
				_switch = InfoPanel.Switch(GetNode<Control>("ContentRoot"), Game.Display.Ui("bag.origin"), 410, 818, () =>
				{
					if (!_owner.IsAlive(this)) return;
					scroll.Visible = _info.Visible;
					_info.Visible = !scroll.Visible;
				});
			}
			_switch!.Show();
			_info.Bind(read, true);
		}
		RefreshActionButton(_content.Action);
		// The full title remains available even for a multi-line ellipsis.
		_iconRect.TooltipText = _content.Title;
	}

	private void SetBody(DetailPanelContent content)
	{
		var body = content.BbCode;
		if (content.Action is { IsEnabled: false, DisabledReason: { Length: > 0 } reason })
			body = $"[color=red]{reason}[/color]\n\n{body}";
		if (content.Title.Length > 12)
			body = content.Title.Replace("[", "[lb]") + "\n\n" + body;
		_contentLabel.Text = JianghuBook.Ink(body);
	}

	private void RefreshActionButton(DetailPanelAction? action)
	{
		_actionButton.Visible = action is not null;
		if (action is null)
		{
			return;
		}

		_actionButton.Text = action.Label;
		_actionButton.Disabled = !action.IsEnabled;
	}

	private async void OnActionButtonPressed()
	{
		var action = _content?.Action;
		if (!_owner.IsAlive(this) || action is null || !action.IsEnabled || _running || _actionButton.Disabled ||
			!UIRoot.Instance.CanRestoreFocus(this))
		{
			return;
		}

		if (_current?.Invoke() != true)
		{
			QueueFree();
			UIRoot.Instance.ShowSuggestion(Game.Ui["book.stale"]);
			return;
		}
		_running = true;
		var owner = Game.CaptureOwner();
		_actionButton.Disabled = true;
		try
		{
			await action.ExecuteAsync();
			if (action.CloseAfterExecute && owner.IsAlive(this) && ReferenceEquals(action, _content?.Action))
				QueueFree();
		}
		catch (OperationCanceledException) when (!owner.IsAlive(this)) { }
		catch (Exception exception)
		{
			Game.Logger.Error("Detail action failed.", exception);
			if (owner.IsAlive(this)) UIRoot.Instance.ShowSuggestion(Game.Display.Ui("panel.unexpected"));
		}
		finally
		{
			_running = false;
			if (owner.IsAlive(this) && !IsQueuedForDeletion() && ReferenceEquals(action, _content?.Action))
				_actionButton.Disabled = false;
		}
	}
}
