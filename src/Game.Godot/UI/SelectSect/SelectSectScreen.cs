using Game.Core.Definitions;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

public partial class SelectSectScreen : Control
{
	private readonly TaskCompletionSource<SectDefinition> _selectionSource = new();
	private SectDefinition[] _sects = [];
	private int _activeSectIndex;

	private TextureRect _background = null!;
	private AvatarBox _masterAvatarBox = null!;
	private Label _sectNameLabel = null!;
	private Label _masterLabel = null!;
	private Label _topSkillLabel = null!;
	private Label _majorLabel = null!;
	private Label _featureLabel = null!;
	private Label _descLabel = null!;
	private TextureButton _prevButton = null!;
	private TextureButton _nextButton = null!;
	private TextureButton _ackButton = null!;

	public override void _Ready()
	{
		_background = GetNode<TextureRect>("%Background");
		_background.Texture = null;
		_masterAvatarBox = GetNode<AvatarBox>("%MasterAvatarBox");
		_sectNameLabel = GetNode<Label>("%SectNameLabel");
		_masterLabel = GetNode<Label>("%MasterLabel");
		_topSkillLabel = GetNode<Label>("%TopSkillLabel");
		_majorLabel = GetNode<Label>("%MajorLabel");
		_featureLabel = GetNode<Label>("%FeatureLabel");
		_descLabel = GetNode<Label>("%DescLabel");
		_prevButton = GetNode<TextureButton>("%PrevButton");
		_nextButton = GetNode<TextureButton>("%NextButton");
		_ackButton = GetNode<TextureButton>("%AckButton");

		_prevButton.Pressed += ShowPreviousSect;
		_nextButton.Pressed += ShowNextSect;
		_ackButton.Pressed += ConfirmSelection;

		InitializeSects();
		Game.OnLanguageChanged(this, Refresh);
		_nextButton.GrabFocus();
	}

	public async Task<SectDefinition> AwaitSelectionAsync(CancellationToken cancellationToken = default)
	{
		using var registration = cancellationToken.CanBeCanceled
			? cancellationToken.Register(() =>
			{
				if (_selectionSource.TrySetCanceled(cancellationToken) && GodotObject.IsInstanceValid(this))
				{
					QueueFree();
				}
			})
			: default;

		return await _selectionSource.Task;
	}

	public override void _ExitTree()
	{
		if (!_selectionSource.Task.IsCompleted)
		{
			_selectionSource.TrySetCanceled();
		}
	}

	private void InitializeSects()
	{
		_sects = Game.ContentRepository.Sects.Values
			.Where(static sect => !string.IsNullOrWhiteSpace(sect.StoryId))
			.ToArray();
		if (_sects.Length == 0)
		{
			throw new InvalidOperationException("No selectable sect definitions are available.");
		}

		_activeSectIndex = 0;
		Refresh();
	}

	private void ShowPreviousSect()
	{
		_activeSectIndex = (_activeSectIndex - 1 + _sects.Length) % _sects.Length;
		Refresh();
	}

	private void ShowNextSect()
	{
		_activeSectIndex = (_activeSectIndex + 1) % _sects.Length;
		Refresh();
	}

	private void ConfirmSelection()
	{
		if (_selectionSource.TrySetResult(_sects[_activeSectIndex]))
		{
			QueueFree();
		}
	}

	private void Refresh()
	{
		GetNode<Label>("ContentRoot/Facts/VBoxContainer/HBoxContainer/Label").Text = Game.Display.Ui("panel.master");
		GetNode<Label>("ContentRoot/Facts/VBoxContainer/HBoxContainer2/Label2").Text = Game.Display.Ui("panel.top_skill");
		GetNode<Label>("ContentRoot/Facts/VBoxContainer/HBoxContainer3/Label3").Text = Game.Display.Ui("panel.main_skill");
		GetNode<Label>("ContentRoot/Facts/VBoxContainer/HBoxContainer4/Label4").Text = Game.Display.Ui("panel.sect");
		GetNode<ScrollContainer>("ContentRoot/Facts").ScrollVertical = 0;
		((ScrollContainer)_descLabel.GetParent()).ScrollVertical = 0;
		var sect = _sects[_activeSectIndex];
		_sectNameLabel.Text = Game.Display.Name(sect);
		_masterLabel.Text = FormatList(Game.Display.SectList(sect, "masterNames", sect.MasterNames), Game.Display.Ui("hero.none"));
		_topSkillLabel.Text = FormatList(Game.Display.SectList(sect, "signatureSkillNames", sect.SignatureSkillNames), Game.Display.Ui("hero.none"));
		_majorLabel.Text = string.IsNullOrWhiteSpace(sect.PrimaryFocus) ? Game.Display.Ui("hero.unknown") : Game.Display.Read(sect, "primaryFocus", sect.PrimaryFocus);
		_featureLabel.Text = FormatList(Game.Display.SectList(sect, "traitTags", sect.TraitTags), Game.Display.Ui("hero.none"));
		_descLabel.Text = Game.Display.Description(sect);
		_background.Texture = AssetResolver.LoadTexture(sect.Background);
		_masterAvatarBox.SetAvatarTexture(ResolveMasterPortrait(sect));
	}

	private static Texture2D? ResolveMasterPortrait(SectDefinition sect)
	{
		var portrait = AssetResolver.LoadTexture(sect.Portrait);
		if (portrait is not null)
		{
			return portrait;
		}

		return Game.State.Party.Members is [{ } hero, ..]
			? AssetResolver.LoadTexture(hero.Portrait)
			: null;
	}

	private static string FormatList(IReadOnlyList<string> values, string fallback)
	{
		var text = string.Join("、", values.Where(static value => !string.IsNullOrWhiteSpace(value)));
		return string.IsNullOrWhiteSpace(text) ? fallback : text;
	}
}
