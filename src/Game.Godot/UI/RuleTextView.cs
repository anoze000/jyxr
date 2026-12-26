using Game.Application.Formatters;
using Game.Core.Battle;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

public sealed record BattleSkillText(BattleState State, BattleEngine Engine, BattleUnit Unit)
{
	private readonly BattleActionContext? _action = State.CurrentAction;
	internal bool IsActive => ReferenceEquals(_action, State.CurrentAction) && ReferenceEquals(State.TryGetUnit(Unit.Id), Unit) &&
		State.CurrentAction?.ActingUnitId == Unit.Id && State.AcceptsCommands;
}

// A subscription belongs to this particular appearance of the node and this session.
// Refresh only visible, explicitly bound descriptions. Forecasting is event driven.
internal sealed class RuleTextView : IDisposable
{
	private readonly MediaOwner _owner;
	private readonly Control _label;
	private readonly Action<RuleTextFormatter> _refresh;
	internal bool IsCurrent => !_disposed && _owner.IsCurrent;
	private readonly SceneTree _tree;
	private ulong _next;
	private bool _disposed;

	public RuleTextView(Control label, Func<RuleTextFormatter, string?> read, Action<string?> show)
		: this(label, formatter => show(read(formatter))) { }

	public RuleTextView(Control label, Action<RuleTextFormatter> refresh)
	{
		_label = label;
		_refresh = refresh;
		_owner = new MediaOwner(label);
		_tree = label.GetTree();
		label.TreeExiting += Expire;
		_tree.ProcessFrame += Tick;
		Update();
	}

	public static RuleTextFormatter Formatter(Control label)
	{
		var font = label.GetThemeFont(label is RichTextLabel ? "normal_font" : "font");
		return new(Game.ContentRepository.Texts, Game.TextLanguage, code => ReadingTypography.Supports(font, code), Game.ContentRepository.DataTexts);
	}

	private void Tick()
	{
		if (_disposed) return;
		if (!_owner.IsCurrent)
		{
			Expire();
			return;
		}
		if (_label.IsVisibleInTree() && Time.GetTicksMsec() >= _next) Update();
	}

	private void Update()
	{
		_next = Time.GetTicksMsec() + 200;
		_refresh(Formatter(_label));
	}

	private void Expire()
	{
		Dispose();
		if (GodotObject.IsInstanceValid(_label)) _label.Visible = false;
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		_tree.ProcessFrame -= Tick;
		_label.TreeExiting -= Expire;
		_owner.Dispose();
	}
}
