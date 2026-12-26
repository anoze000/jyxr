using Godot;

namespace Game.Godot.UI;

public partial class SelectHeadSlot : JyButton
{
	private TextureRect _textureRect = null!;
	private TextureRect _tickMark = null!;

	public string PortraitId { get; private set; } = string.Empty;

	public override void _Ready()
	{
		_textureRect = GetNode<TextureRect>("%TextureRect");
		_textureRect.Texture = null;
		_tickMark = GetNode<TextureRect>("%TickMark");
	}

	public void Setup(string portraitId, Texture2D? image, bool selected, bool local)
	{
		PortraitId = portraitId;
		Modulate = Colors.White;
		_textureRect.Texture = image;
		Disabled = local && image == null;
		_tickMark.Visible = selected;
	}
}
