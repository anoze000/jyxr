using Godot;

namespace Game.Godot.UI;

public partial class InventoryTagButton : Button
{
	public void Configure(string displayName, bool selected, Action pressed)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
		ArgumentNullException.ThrowIfNull(pressed);

		JianghuBook.ActionStyle(this, 27);
		foreach (var state in new[] { "font_color", "font_focus_color", "font_pressed_color", "font_hover_color",
			"font_hover_pressed_color", "font_disabled_color" }) RemoveThemeColorOverride(state);
		Text = displayName;
		Disabled = selected;
		Modulate = selected ? new Color(1.0f, 0.92f, 0.68f) : Colors.White;
		Pressed += pressed;
	}
}
