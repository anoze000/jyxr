using Game.Application;
using Godot;

namespace Game.Godot.UI;

public partial class ConsolePanel : JyPanel
{
	private const int MaxConsoleLineCount = 12;
	private readonly List<string> _consoleLines = [];
	private LineEdit _consoleInput = null!;
	private RichTextLabel _consoleOutput = null!;
	private Button _executeButton = null!;

	public override void _Ready()
	{
		base._Ready();

		_consoleInput = GetNode<LineEdit>("%ConsoleInput");
		_consoleOutput = GetNode<RichTextLabel>("%ConsoleOutput");
		_executeButton = GetNode<Button>("%ExecuteButton");
		_executeButton.Pressed += OnExecutePressed;
		_consoleInput.TextSubmitted += OnConsoleTextSubmitted;

		if (!Game.Config.ConsoleEnabled)
		{
			QueueFree();
			return;
		}

		JianghuBook.LabelStyle(GetNode<Label>("ContentRoot/ConsoleTitle"), true);
		JianghuBook.LabelStyle(GetNode<Label>("ContentRoot/ConsoleSubtitle"));
		JianghuBook.Open(this, "console", Presentation.Reading.VisualArea.Journal);
		void Localize()
		{
			GetNode<Label>("ContentRoot/ConsoleTitle").Text = Game.Display.Ui("console.heading");
			GetNode<Label>("ContentRoot/ConsoleSubtitle").Text = Game.Display.Ui("console.caption");
			_consoleInput.PlaceholderText = Game.Display.Ui("console.input");
			_executeButton.Text = Game.Display.Ui("console.run");
		}
		Localize();
		Game.OnLanguageChanged(this, Localize);
		AppendConsoleLine(Game.Display.Ui("panel.system"), Game.Display.Ui("console.help"));
		AppendConsoleLine(Game.Display.Ui("panel.system"), Game.Display.Ui("console.example", "item 道口烧鸡 / log \"踏入江湖\""));
		if (!Game.IsMobilePlatform)
		{
			_consoleInput.CallDeferred(Control.MethodName.GrabFocus);
		}
	}

	private void OnExecutePressed() => SubmitConsoleCommand(_consoleInput.Text);

	private void OnConsoleTextSubmitted(string text) => SubmitConsoleCommand(text);

	private async void SubmitConsoleCommand(string text)
	{
		var commandLine = text.Trim();
		if (string.IsNullOrWhiteSpace(commandLine))
		{
			AppendConsoleLine(Game.Display.Ui("console.title"), Game.Display.Ui("console.empty"));
			return;
		}

		var owner = Game.CaptureOwner();
		try
		{
			await Game.StoryService.CommandLine.ExecuteAsync(commandLine);
			if (!owner.IsAlive(this)) return;
			_consoleInput.Clear();
			AppendConsoleLine(Game.Display.Ui("console.title"), Game.Display.Ui("console.executed", commandLine));
		}
		catch (Exception exception)
		{
			Game.Logger.Error($"Console command failed: {commandLine}", exception);
			if (owner.IsAlive(this)) AppendConsoleLine(Game.Display.Ui("console.error"), exception.Message);
		}
	}

	private void AppendConsoleLine(string source, string message)
	{
		if (!GodotObject.IsInstanceValid(this) || !IsInsideTree())
		{
			return;
		}

		_consoleLines.Add($"【{source}】  {message}");
		while (_consoleLines.Count > MaxConsoleLineCount)
		{
			_consoleLines.RemoveAt(0);
		}

		_consoleOutput.Clear();
		foreach (var line in _consoleLines)
		{
			_consoleOutput.AppendText(line + "\n");
		}
	}
}
