using Game.Application;
using Godot;

namespace Game.Godot.UI;

public partial class JyPanel : Control, IPanelBackHandler
{
	[Signal]
	public delegate void ClosePanelRequestedEventHandler();

	protected JyButton CloseButton { get; private set; } = null!;
	private protected LayoutPage? CustomPage { get; private set; }
	private protected void EnableLayout(string page, Action refresh, Action<string> activate, Control? sibling = null)
	{
		var ui = UIRoot.Instance;
		var selection = new Presentation.Collections.PageCursor();
		var native = GetChildren().OfType<Control>().ToList();
		if (sibling != null) native.Add(sibling);
		var hidden = new List<Control>();
		void Restore()
		{
			if (CustomPage == null) return;
			CustomPage.Hide();
			CustomPage.QueueFree();
			CustomPage = null;
			foreach (var item in hidden) item.Show();
			hidden.Clear();
		}
		void Activate(string key)
		{
			if (key == "back") HandleBack();
			else if (key is "open" or "previous" or "next") activate(key);
			else
			{
				Restore();
				if (key != "native") activate(key);
				if (CloseButton.IsVisibleInTree() && CloseButton.FocusMode != FocusModeEnum.None) CloseButton.GrabFocus();
			}
		}
		void LoadPage()
		{
			if (IsQueuedForDeletion()) return;
			Restore();
			if (ui.PageTheme is not { } theme || Resources.AssetResolver.Themes.Page(theme, page) is not { } spec)
				return;
			var view = new LayoutPage { Name = "LayoutPage" };
			AddChild(view);
			try
			{
				view.Setup(spec, selection, Activate);
				CustomPage = view;
				refresh();
				foreach (var item in native.Where(x => x.Visible))
				{
					hidden.Add(item);
					item.Hide();
				}
				view.FocusStart();
			}
			catch (Exception e)
			{
				Restore();
				if (!view.IsQueuedForDeletion()) view.QueueFree();
				Game.Logger.Error($"{spec.Location} 布局失败，恢复原页面。", e);
			}
		}
		ui.LayoutChanged += LoadPage;
		TreeExiting += () => ui.LayoutChanged -= LoadPage;
		LoadPage();
	}

	public override void _Ready()
	{
		CloseButton = GetNode<JyButton>("%CloseButton");
		ClosePanelRequested += QueueFree;
	}

	public virtual void HandleBack()
	{
		if ((CustomPage?.IsVisibleInTree() == true || CloseButton.IsVisibleInTree()) && !CloseButton.Disabled)
		{
			OnCloseButtonPressed();
		}
	}

	private void OnCloseButtonPressed()
	{
		EmitSignal(SignalName.ClosePanelRequested);
	}
}
