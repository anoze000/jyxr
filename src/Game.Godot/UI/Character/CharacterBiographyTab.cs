using Game.Application.Formatters;
using Game.Core.Model.Character;
using Godot;

namespace Game.Godot.UI;

public partial class CharacterBiographyTab : Control
{
	private RichTextLabel _biographyLabel = null!;

	public override void _Ready()
	{
		_biographyLabel = GetNode<RichTextLabel>("%BiographyLabel");
		_biographyLabel.ScrollFollowing = false;
		JianghuBook.TextStyle(_biographyLabel);
	}

	public void Setup(CharacterInstance character)
	{
		ArgumentNullException.ThrowIfNull(character);
		var body = JianghuBook.Ink(CharacterBiographyFormatter.FormatCn(character, Game.ContentRepository, Game.Display));
		if (_biographyLabel.Text != body)
		{
			_biographyLabel.Text = body;
			_biographyLabel.ScrollToLine(0);
		}
	}
}
