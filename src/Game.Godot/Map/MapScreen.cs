using Game.Application;
using Game.Godot.UI;
using Game.Core.Definitions;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.Map;

public partial class MapScreen : Control
{
	private MapEnterResult? _pendingInitialResult;
	private bool _isHandlingInteraction;

	[Export]
	public PackedScene MapEntityBoxScene { get; set; } = null!;

	private Control _mapBigTab = null!;
	private Control _mapSmallTab = null!;
	private Control _cameraButton = null!;
	private TextureRect _smallMapBackground = null!;
	private ColorRect _smallMapTimeDim = null!;
	private HBoxContainer _mapEntityList = null!;
	private ScrollContainer _smallMapLocationScroll = null!;
	private MapLocationTooltipLayer _locationTooltipLayer = null!;
	private Control _bottomBox = null!;
	private RichTextLabel _mapDescriptionLabel = null!;
	private IDisposable? _clockChangedSubscription;
	private bool _isStoryPresentationActive;
	private MapEnterResult? _shown;
	private Label? _reminder;
	private double _reminderDelay;

	public override void _Ready()
	{
		_mapBigTab = GetNode<Control>("%MapBigTab");
		_mapSmallTab = GetNode<Control>("%MapSmallTab");
		_locationTooltipLayer = GetNode<MapLocationTooltipLayer>("%TooltipHost");
		_locationTooltipLayer.LocationActivated += OnLocationPressed;
		InitializeLargeMapNodes();
		_smallMapBackground = GetNode<TextureRect>("%SmallMapBackground");
		_smallMapTimeDim = GetNode<ColorRect>("%SmallMapTimeDim");
		_cameraButton = GetNode<Control>("%CameraButton");
		_smallMapLocationScroll = GetNode<ScrollContainer>("%SmallMapLocationScroll");
		_mapEntityList = GetNode<HBoxContainer>("%MapEntityList");
		_bottomBox = GetNode<Control>("%BottomBox");
		_mapDescriptionLabel = GetNode<RichTextLabel>("%MapDescriptionLabel");
		_mapDescriptionLabel.AddThemeFontOverride("normal_font", JianghuTheme.Face(Presentation.Reading.VisualFace.Kai));
		_mapDescriptionLabel.AddThemeConstantOverride("line_separation", 8);
		_mapDescriptionLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_mapDescriptionLabel.Language = Game.TextLanguage;
		UIRoot.Instance.Themes.Mount(this, "map");
		_clockChangedSubscription = Game.Session.Events.Subscribe<ClockChangedEvent>(OnClockChanged);
		Game.OnLanguageChanged(this, () =>
		{
			_locationTooltipLayer.Dismiss();
			_mapDescriptionLabel.Language = Game.TextLanguage;
			if (_shown is { } shown)
			{
				_mapDescriptionLabel.Text = Game.Display.Description(shown.Map);
				if (shown.Map.Kind == MapKind.Large)
				{
					_largeMapView.RefreshImages(shown.Map.Picture);
					ApplyLargeMapTimeLighting();
				}
				else SetSmallMapBackground(shown.Map.Picture);
			}
			RefreshReminder();
		});
		_smallMapLocationScroll.ScrollStarted += _locationTooltipLayer.Dismiss;
		SetProcess(Game.Session.Reminders.Enabled);
		if (Game.Session.Reminders.Enabled)
		{
			_reminder = new Label
			{
				Name = "TaskReminder", MouseFilter = MouseFilterEnum.Ignore, ClipText = true,
				HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
				TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
			};
			AddChild(_reminder);
			_reminder.SetAnchorsPreset(LayoutPreset.CenterTop);
			_reminder.OffsetLeft = -380;
			_reminder.OffsetRight = 380;
			_reminder.OffsetTop = 110;
			_reminder.OffsetBottom = 160;
			_reminder.AddThemeFontSizeOverride("font_size", 25);
			_reminder.AddThemeColorOverride("font_color", new Color("ffebb4"));
			_reminder.AddThemeColorOverride("font_outline_color", new Color("171816"));
			_reminder.AddThemeConstantOverride("outline_size", 7);
			RefreshReminder();
		}

		if (_pendingInitialResult is not null)
		{
			if (!Game.Audio.TrySceneMusic(SoundEvent.Map, _pendingInitialResult.Map.Id))
				Game.Audio.PlayBgm(_pendingInitialResult.Map.Musics);
			Apply(_pendingInitialResult);
			_pendingInitialResult = null;
		}
	}

	public override void _Process(double delta)
	{
		if (_reminder == null || !IsVisibleInTree() || (_reminderDelay -= delta) > 0) return;
		_reminderDelay = .18;
		RefreshReminder();
	}

	private void RefreshReminder()
	{
		if (_reminder == null) return;
		string? title = _isStoryPresentationActive || _isHandlingInteraction || Game.Session.Execution.Pending != null ? null :
			Game.Session.Reminders.Headline(Game.TextLanguage);
		_reminder.Text = title ?? "";
		_reminder.Visible = title != null;
	}

	public override void _ExitTree()
	{
		_locationTooltipLayer.Dismiss();
		_clockChangedSubscription?.Dispose();
		_clockChangedSubscription = null;
	}

	private void OnClockChanged(ClockChangedEvent _)
	{
		if (_mapBigTab.Visible)
		{
			ApplyLargeMapTimeLighting();
			return;
		}

		if (_mapSmallTab.Visible)
		{
			ApplySmallMapTimeLighting();
		}
	}

	public void SetStoryPresentationActive(bool active)
	{
		_isStoryPresentationActive = active;
		ApplyStoryPresentationVisibility();
	}

	public void Initialize(MapEnterResult result)
	{
		ArgumentNullException.ThrowIfNull(result);
		_pendingInitialResult = result;
	}

	public bool IsHandlingInteraction => _isHandlingInteraction;

	public void Refresh(MapEnterResult result) => Apply(result);

	private void Apply(MapEnterResult result)
	{
		_locationTooltipLayer.Dismiss();
		_shown = result;
		_mapDescriptionLabel.Text = Game.Display.Description(result.Map);

		if (result.Map.Kind == MapKind.Large)
		{
			World.Instance.SetBackground(result.Map.Picture);
			_mapBigTab.Show();
			_mapSmallTab.Hide();
			FillLargeMap(result);
		}
		else
		{
			World.Instance.SetBackground(result.Map.Picture);
			_mapBigTab.Hide();
			_mapSmallTab.Show();
			FillSmallMap(result);
		}

		ApplyStoryPresentationVisibility();
	}

	private void FillSmallMap(MapEnterResult result)
	{
		SetSmallMapBackground(result.Map.Picture);
		ClearChildren(_mapEntityList);

		foreach (var location in result.Locations)
		{
			_mapEntityList.AddChild(CreateEntityButton(MapEntityBoxScene, location));
		}
	}

	private MapEntityButton CreateEntityButton(
		PackedScene scene,
		MapObjectState location)
	{
		var instance = scene.Instantiate();
		if (instance is not MapEntityButton button)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Map entity scene root must be MapEntityButton.");
		}

		button.Setup(location);
		button.LocationPressed += _locationTooltipLayer.Request;
		return button;
	}

	private async void OnLocationPressed(MapObjectState location)
	{
		if (_isHandlingInteraction)
		{
			return;
		}

		_isHandlingInteraction = true;
		_locationTooltipLayer.Dismiss();
		var session = Game.Session;
		var state = session.State;

		try
		{
			await HandleLocationPressedAsync(location);
		}
		catch (OperationCanceledException) when (!ReferenceEquals(session, Game.Session) || !ReferenceEquals(state, session.State))
		{
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Handling map interaction failed.", exception);
			UIRoot.Instance.ShowSuggestion(exception.Message);
		}
		finally
		{
			if (GodotObject.IsInstanceValid(this))
			{
				_isHandlingInteraction = false;
			}
		}
	}

	private async Task HandleLocationPressedAsync(MapObjectState location)
	{
		var session = Game.Session;
		BeginLargeMapTimeLightingDeferral();
		MapInteractionResult result;
		try
		{
			result = session.MapService.InteractWithLocation(location);
		}
		catch
		{
			EndLargeMapTimeLightingDeferral();
			throw;
		}

		using var interaction = result;
		await PlayLargeMapInteractionMovementAsync(result.Movement);
		if (!ReferenceEquals(session, Game.Session))
		{
			return;
		}

		await session.MapService.ExecuteInteractionAsync(result);
	}

	private void SetSmallMapBackground(string? resourceId)
	{
		var texture = AssetResolver.LoadTexture(resourceId);
		_smallMapBackground.Texture = texture;
		_smallMapBackground.Visible = texture is not null && !_isStoryPresentationActive;

		if (texture is null)
		{
			_smallMapTimeDim.Hide();
			return;
		}

		ApplySmallMapTimeLighting();
	}

	private void ApplySmallMapTimeLighting()
	{
		if (_isStoryPresentationActive || !_smallMapBackground.Visible || _smallMapBackground.Texture is null)
		{
			_smallMapTimeDim.Hide();
			return;
		}

		var dimAlpha = MapTimeLighting.GetDimAlpha(Game.State.Clock.TimeSlot);
		_smallMapTimeDim.Color = new Color(0f, 0f, 0f, dimAlpha);
		_smallMapTimeDim.Visible = dimAlpha > 0f;
	}

	private static void ClearChildren(Node node)
	{
		foreach (var child in node.GetChildren())
		{
			child.QueueFree();
		}
	}

	private void ApplyStoryPresentationVisibility()
	{
		RefreshReminder();
		_locationTooltipLayer.Dismiss();
		if (_isStoryPresentationActive)
		{
			if (_mapBigTab.Visible)
			{
				_largeMapView.Hide();
				_largeMapView.ResetInputState();
			}

			if (_mapSmallTab.Visible)
			{
				_smallMapBackground.Hide();
				_smallMapTimeDim.Hide();
			}

			_smallMapLocationScroll.Hide();
			_bottomBox.Hide();
			_cameraButton.Hide();
			return;
		}

		if (_mapBigTab.Visible)
		{
			_largeMapView.Show();
			_smallMapLocationScroll.Hide();
			_bottomBox.Hide();
			_cameraButton.Hide();
			return;
		}

		_largeMapView.Hide();
		_largeMapView.ResetInputState();
		_smallMapBackground.Visible = _smallMapBackground.Texture is not null;
		ApplySmallMapTimeLighting();
		_smallMapLocationScroll.Show();
		_bottomBox.Show();
		//_cameraButton.Show();
	}
}
