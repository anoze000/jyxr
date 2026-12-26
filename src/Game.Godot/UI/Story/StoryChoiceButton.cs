using Game.Godot.UI;
using Godot;

namespace Game.Godot.UI.Story;

public partial class StoryChoiceButton : JyButton
{
	private AutoFitRichTextLabel _label = null!;
	private string _text = string.Empty;

	public override void _Ready()
	{
		base._Ready();
		_label = GetNode<AutoFitRichTextLabel>("%ChoiceLabel");
		var minimum = CustomMinimumSize;
		float padding = Math.Max(0, minimum.Y - _label.Size.Y);
		_label.WrappedHeight += height =>
		{
			if (!_label.Visible) return; // Rich choices own their own caption and row height.
			if (height + padding > minimum.Y && !_label.HasThemeConstantOverride("outline_size"))
			{
				_label.AddThemeConstantOverride("outline_size", 5);
				_label.AddThemeColorOverride("font_outline_color", Colors.Black);
			}
			SizeCaption(_label, height, minimum, padding);
		};
		Sync();
	}

	// The original brush has transparent upper/lower edges. Keep all lines
	// inside the ink and grow the actual hit area along with the texture.
	internal void SizeCaption(RichTextLabel label, float height, Vector2 minimum, float padding)
	{
		float row = Math.Max(minimum.Y, height + padding);
		if (row > minimum.Y)
			row = Math.Max(row, Mathf.Ceil(height * (FontTarget == "choice.bold" ? 1.28f : 1.55f)));
		label.Size = new(label.Size.X, height);
		label.Position = new(label.Position.X, (row - height) / 2 - (FontTarget == "choice.bold" ? 4 : 8));
		CustomMinimumSize = new(minimum.X, row);
		// Round off the pale corners beneath long lines without changing the
		// button's texture, author overlays or the unwrapped baseline.
		if (label.Theme == null) return;
		bool wrapped = height > 100 && ReadingTypography.Current.Palette == Presentation.Reading.ReadingPalette.Original;
		if (wrapped && !label.Theme.HasStylebox("normal", "RichTextLabel"))
		{
			var backing = new StyleBoxFlat { BgColor = new Color("0D100FE6") };
			backing.SetCornerRadiusAll(8);
			backing.SetExpandMarginAll(6);
			label.Theme.SetStylebox("normal", "RichTextLabel", backing);
		}
		else if (!wrapped && label.Theme.HasStylebox("normal", "RichTextLabel"))
			label.Theme.ClearStylebox("normal", "RichTextLabel");
	}

	internal void StyleCaption()
	{
		var prefs = ReadingTypography.Current;
		var themes = UIRoot.Instance.Themes;
		_label.Theme = JianghuTheme.Reading(Presentation.Reading.VisualArea.Dialogue, prefs,
			Game.TextLanguage, "option", FontTarget);
		int? size = prefs.Option.Size ?? themes.Trace(_label)?.Number("fontSize");
		_label.FitMaximumFontSize = size ?? 50;
		_label.FitMinimumFontSize = size ?? 30;
		themes.Restyle(_label, () => _label.AddThemeConstantOverride("line_separation", prefs.Option.Gap ?? 0));
	}

	internal string FontTarget => SceneFilePath.EndsWith("story_bold_choice_button.tscn", StringComparison.Ordinal)
		? "choice.bold" : "choice.regular";

	public void Configure(string? text)
	{
		_text = text ?? string.Empty;
		Sync();
	}

	private void Sync()
	{
		if (!IsInsideTree())
		{
			return;
		}

		_label.SetContent(_text);
	}
}
