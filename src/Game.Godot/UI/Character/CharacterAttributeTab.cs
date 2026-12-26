using System.Globalization;
using Game.Core.Model;
using Game.Core.Model.Character;
using Godot;

namespace Game.Godot.UI;

public partial class CharacterAttributeTab : Control
{
	private static readonly (StatType StatType, string NodeName)[] DisplayedStats =
	[
		(StatType.Quanzhang, "QuanzhangLabel"),
		(StatType.Jianfa, "JianfaLabel"),
		(StatType.Daofa, "DaofaLabel"),
		(StatType.Qimen, "QimenLabel"),
		(StatType.Bili, "BiliLabel"),
		(StatType.Shenfa, "ShenfaLabel"),
		(StatType.Wuxing, "WuxingLabel"),
		(StatType.Fuyuan, "FuyuanLabel"),
		(StatType.Gengu, "GenguLabel"),
		(StatType.Dingli, "DingliLabel"),
	];

	private static readonly (string ButtonName, StatType StatType)[] AssignableStats =
	[
		("AddBiliButton", StatType.Bili),
		("AddShenfaButton", StatType.Shenfa),
		("AddWuxingButton", StatType.Wuxing),
		("AddFuyuanButton", StatType.Fuyuan),
		("AddGenguButton", StatType.Gengu),
		("AddDingliButton", StatType.Dingli),
	];

	private JyButton _addPointButton = null!;
	private Label _pointLabel = null!;
	private Control _assignStatWidget = null!;
	private JyButton _assignStatCloseButton = null!;
	private string _characterId = string.Empty;
	private bool _isReadOnly;

	public bool IsReadOnly
	{
		get => _isReadOnly;
		set
		{
			_isReadOnly = value;
			if (_isReadOnly && IsInsideTree())
			{
				HideAssignStatWidget();
			}
		}
	}

	public override void _Ready()
	{
		void Localize()
		{
			GetNode<Label>("Columns/Column1/Names/QuanzhangName").Text = Game.Display.Ui("stat.quanzhang");
			GetNode<Label>("Columns/Column1/Names/JianfaName").Text = Game.Display.Ui("stat.jianfa");
			GetNode<Label>("Columns/Column1/Names/DaofaName").Text = Game.Display.Ui("stat.daofa");
			GetNode<Label>("Columns/Column1/Names/QimenName").Text = Game.Display.Ui("stat.qimen");
			GetNode<Label>("Columns/Column2/Names/BiliName").Text = Game.Display.Ui("stat.bili");
			GetNode<Label>("Columns/Column2/Names/ShenfaName").Text = Game.Display.Ui("stat.shenfa");
			GetNode<Label>("Columns/Column2/Names/WuxingName").Text = Game.Display.Ui("stat.wuxing");
			GetNode<Label>("Columns/Column3/Names/FuyuanName").Text = Game.Display.Ui("stat.fuyuan");
			GetNode<Label>("Columns/Column3/Names/GenguName").Text = Game.Display.Ui("stat.gengu");
			GetNode<Label>("Columns/Column3/Names/DingliName").Text = Game.Display.Ui("stat.dingli");
			GetNode<Label>("AssignStatWidget/HBoxContainer/AddBiliButton/Label").Text = Game.Display.Ui("stat.bili");
			GetNode<Label>("AssignStatWidget/HBoxContainer/AddShenfaButton/Label").Text = Game.Display.Ui("stat.shenfa");
			GetNode<Label>("AssignStatWidget/HBoxContainer/AddWuxingButton/Label").Text = Game.Display.Ui("stat.wuxing");
			GetNode<Label>("AssignStatWidget/HBoxContainer/AddFuyuanButton/Label").Text = Game.Display.Ui("panel.assign_fortune");
			GetNode<Label>("AssignStatWidget/HBoxContainer/AddGenguButton/Label").Text = Game.Display.Ui("stat.gengu");
			GetNode<Label>("AssignStatWidget/HBoxContainer/AddDingliButton/Label").Text = Game.Display.Ui("stat.dingli");
		}
		Localize();
		Game.OnLanguageChanged(this, Localize);
		_addPointButton = GetNode<JyButton>("%AddPointButton");
		_pointLabel = GetNode<Label>("%PointLabel");
		JianghuBook.LabelStyle(_pointLabel, true);
		_pointLabel.AddThemeFontSizeOverride("font_size", 36);
		_assignStatWidget = GetNode<Control>("%AssignStatWidget");
		_assignStatCloseButton = GetNode<JyButton>("%CloseButton");

		_addPointButton.Pressed += OnAddPointButtonPressed;
		_assignStatCloseButton.Pressed += HideAssignStatWidget;

		foreach (var (buttonName, statType) in AssignableStats)
		{
			var button = GetNode<JyButton>($"%{buttonName}");
			button.Pressed += () => OnAssignStatButtonPressed(statType);
		}

		HideAssignStatWidget();
		_addPointButton.Disabled = true;
	}

	public void Setup(CharacterInstance character)
	{
		ArgumentNullException.ThrowIfNull(character);
		if (_characterId != character.Id) HideAssignStatWidget();
		_characterId = character.Id;
		_pointLabel.Text = character.UnspentStatPoints.ToString(CultureInfo.InvariantCulture);
		_addPointButton.Disabled = IsReadOnly || character.UnspentStatPoints <= 0;

		if (IsReadOnly || character.UnspentStatPoints <= 0)
		{
			HideAssignStatWidget();
		}

		foreach (var (statType, nodeName) in DisplayedStats)
		{
			var label = GetNode<Label>($"%{nodeName}");
			var baseValue = character.GetBaseStat(statType);
			var finalValue = Mathf.RoundToInt(character.GetStat(statType));
			label.Text = $"{baseValue}({finalValue - baseValue:+0;-0;0})";
		}
	}

	private void OnAddPointButtonPressed()
	{
		if (IsReadOnly || _addPointButton.Disabled)
		{
			return;
		}

		_assignStatWidget.Show();
	}

	private void OnAssignStatButtonPressed(StatType statType)
	{
		if (IsReadOnly || !_assignStatWidget.IsVisibleInTree())
		{
			return;
		}

		if (string.IsNullOrWhiteSpace(_characterId))
		{
			throw new InvalidOperationException("CharacterAttributeTab is not initialized with a character.");
		}

		Game.CharacterService.AllocateStat(_characterId, statType);
		Game.Audio.PlaySfx("音效.加点");
	}

	public bool TryCloseAssignStatWidget()
	{
		if (!_assignStatWidget.IsVisibleInTree())
		{
			return false;
		}

		HideAssignStatWidget();
		return true;
	}

	private void HideAssignStatWidget()
	{
		_assignStatWidget.Hide();
	}
}
