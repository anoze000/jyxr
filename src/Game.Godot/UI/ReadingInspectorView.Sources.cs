using Game.Application;
using Game.Core.Definitions;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

internal sealed partial class ReadingInspectorView
{
	private sealed class Link(Control control, InspectionTarget target, Func<IInspectableText?> binding,
		Func<bool> available, bool clickable, int index = -1, int start = 0)
	{
		public Control Control => control;
		public InspectionTarget Target => target;
		public Func<IInspectableText?> Binding => binding;
		public int Index => index;
		public int Start => start;
		public bool Clickable => clickable;
		public bool Available => IsInstanceValid(control) && control.IsVisibleInTree() && available();
	}

	private readonly List<Link> _links = [];
	private readonly Dictionary<RichTextLabel, int> _hot = [];
	private readonly Dictionary<Control, Action> _unbind = [];
	private Link? _selected;
	private Control? _returnFocus;
	private readonly List<Action> _cancelPress = [];

	internal void CancelPressOnInspect(Action cancel) => _cancelPress.Add(cancel);

	internal void BindButton(ReadingButtonView button, Control main, Control? help)
	{
		if (!button.Inspectable) return;
		_cancelPress.Add(button.CancelForInspection);
		void Update()
		{
			var state = button.State;
			if (state.Hint is not { } hint || !state.Visible || state.Offer is not { } offer)
			{
				Remove(main);
				if (help != null) Remove(help);
				return;
			}
			IInspectableText? Binding() => button.ReadHelp(offer.Target) as IInspectableText;
			var term = new ReadingTerm(state.Key.Split(':')[0], "button", state.Key);
			var options = new ReadingInspection(hint.Trigger == ButtonHintTrigger.Click ? null : hint.DelayMs, hint.Panel);
			var target = new InspectionTarget(term, offer.Target,
				button.Caption?.PlainText ?? "", options, () =>
					Binding()?.Render(ReadingLayout.Hint, Game.TextLanguage,
						code => ReadingTypography.Supports(LocaleFonts.Select("hint", Game.TextLanguage,
							"inspector.body", _preferences.ReadableFont), code), ReadingTextView.HintGlyph));
			BindControl(main, target, !state.Enabled && hint.Trigger != ButtonHintTrigger.Hover, Binding);
			if (help != null) BindControl(help, target, true, Binding);
		}
		button.Refreshed += Update;
		void Help(ReadingButtonState _)
		{
			if (!_closed && !State.Continuous && help != null) Inspect(Find(help));
		}
		button.HelpRequested += Help;
		_disconnect.Add(() =>
		{
			button.Refreshed -= Update;
			button.HelpRequested -= Help;
		});
		Update();
	}

	private readonly List<Action> _disconnect = [];

	internal void BindControl(Control control, InspectionTarget target, bool clickable,
		Func<IInspectableText?>? binding = null)
	{
		var old = _links.Find(l => l.Control == control);
		if (old != null && old.Target.Term == target.Term && Equals(old.Target.Instance, target.Instance)
			&& old.Target.Options == target.Options && old.Target.Caption == target.Caption && old.Clickable == clickable)
			return;
		Remove(control);
		_links.Add(new(control, target, binding ?? (() => null), () => true, clickable));
	}

	internal void Remove(Control control)
	{
		var layer = _cards.Find(c => c.Origin.Control == control);
		if (layer != null) State.Close(layer.Layer);
		Forget(control);
	}

	private void Forget(Control control)
	{
		if (_selected?.Control == control) _selected = null;
		_links.RemoveAll(l => l.Control == control);
		if (_unbind.Remove(control, out var detach)) detach();
	}

	internal void BindText(RichTextLabel label, ReadingLine line, Func<IInspectableText?> source,
		InspectionLayer? parent = null, Func<int, int, bool>? onPage = null)
	{
		Forget(label);
		var filter = label.MouseFilter;
		label.MouseFilter = Control.MouseFilterEnum.Pass;
		void Start(Variant meta) => _hot[label] = meta.AsInt32() - 1;
		void End(Variant meta)
		{
			if (_hot.GetValueOrDefault(label, -1) == meta.AsInt32() - 1) _hot.Remove(label);
		}
		void Leave() => _hot.Remove(label);
		// A first click can arrive without a prior hover (touch, resize, scroll).
		// Godot still supplies the shaped metadata on release, before the parent button.
		void Click(Variant meta)
		{
			if (_closed || !Visible || !_current() || _available?.Invoke() == false) return;
			var link = _links.Find(l => l.Control == label && l.Index == meta.AsInt32() - 1 && l.Available);
			if (link == null) return;
			label.AcceptEvent();
			foreach (var cancel in _cancelPress) cancel();
			Inspect(link);
		}
		label.MetaClicked += Click;
		label.Resized += Leave;
		label.MetaHoverStarted += Start;
		label.MetaHoverEnded += End;
		label.MouseExited += Leave;
		_unbind[label] = () =>
		{
			Leave();
			if (!IsInstanceValid(label)) return;
			label.MetaClicked -= Click;
			label.Resized -= Leave;
			label.MetaHoverStarted -= Start;
			label.MetaHoverEnded -= End;
			label.MouseExited -= Leave;
			label.MouseFilter = filter;
		};

		int offset = 0;
		for (int i = 0; i < line.Runs.Count; i++)
		{
			var run = line.Runs[i];
			int index = i, begin = offset;
			offset += run.Icon == null ? ReadingPositions.ForDisplay(run.Text).EnumerateRunes().Count() : 1;
			int end = offset;
			if (run.Term is not { } term || run.Inspection is not { } options) continue;
			bool Available() => onPage == null || onPage(begin, end);
			ReadingLine? Read()
			{
				if (!Available() || source() is not { IsCurrent: true } binding) return null;
				if (parent != null && !parent.Line.Runs.Any(r => r.Term == term && r.Inspection != null)) return null;
				var font = LocaleFonts.Select("hint", Game.TextLanguage, "inspector.body", _preferences.ReadableFont);
				return binding.Describe(term, Game.TextLanguage, code => ReadingTypography.Supports(font, code),
					ReadingTextView.HintGlyph);
			}
			var target = new InspectionTarget(term, null, run.Text, options, Read, parent);
			_links.Add(new(label, target, source, Available, true, index, begin));
		}
	}

	private Link? Find(Control? control)
	{
		if (control == null) return null;
		int index = control is RichTextLabel label ? _hot.GetValueOrDefault(label, -1) : -1;
		var link = _links.Find(l => l.Control == control && l.Index == index && l.Available);
		// A rich caption can carry its own inline terms above the surrounding button hint.
		return link ?? (control is RichTextLabel && control.GetParent() is BaseButton button
			? _links.Find(l => l.Control == button && l.Index == -1 && l.Available) : null);
	}

	private void Navigate(bool reverse)
	{
		var parent = State.Layers.LastOrDefault();
		var options = _links.Where(l => l.Target.Parent == parent && l.Available).ToList();
		if (options.Count == 0) return;
		int start = _selected == null ? -1 : options.IndexOf(_selected);
		_selected = options[start < 0 ? reverse ? options.Count - 1 : 0 :
			(start + (reverse ? -1 : 1) + options.Count) % options.Count];
		if (_selected.Index >= 0 && _selected.Control is RichTextLabel label && parent != null)
		{
			int line = label.GetCharacterLine(_selected.Start);
			if (line >= 0) label.ScrollToLine(line);
		}
		if (_selected.Control.GetFocusModeWithOverride() is Control.FocusModeEnum.All or Control.FocusModeEnum.Click)
			_selected.Control.GrabFocus();
	}

	private void Inspect(Link? link, bool toggle = false)
	{
		if (link != null && !link.Available) link = null;
		State.Inspect(link?.Target, toggle);
		_selected = null;
		Render();
	}
}
