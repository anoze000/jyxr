using Godot;

namespace Game.Godot.UI;

[GlobalClass]
public partial class AutoFitRichTextLabel : RichTextLabel
{
	private const int DefaultMaximumFontSize = 50;
	private const int DefaultMinimumFontSize = 30;

	private int _maximumFontSize = DefaultMaximumFontSize;
	private int _minimumFontSize = DefaultMinimumFontSize;
	private int _appliedFontSize = -1;
	private bool _fitScheduled;
	private bool _active;
	private bool _isApplyingFontSize;
	private float _lineBox;
	internal event Action<float>? WrappedHeight;

	[Export(PropertyHint.Range, "1,256,1")]
	public int FitMaximumFontSize
	{
		get => _maximumFontSize;
		set
		{
			_maximumFontSize = Math.Max(1, value);
			ScheduleFit();
		}
	}

	[Export(PropertyHint.Range, "1,256,1")]
	public int FitMinimumFontSize
	{
		get => _minimumFontSize;
		set
		{
			_minimumFontSize = Math.Max(1, value);
			ScheduleFit();
		}
	}

	public override void _EnterTree()
	{
		_active = true;
		if (IsNodeReady()) ScheduleFit();
	}

	public override void _ExitTree()
	{
		// A skin can restore overrides during NodeRemoved, after the process list
		// has already released this label but before IsInsideTree becomes false.
		_active = false;
		_fitScheduled = false;
		SetProcess(false);
	}

	public override void _Ready()
	{
		Threaded = false;
		BbcodeEnabled = true;
		FitContent = false;
		AutowrapMode = TextServer.AutowrapMode.Off;
		ScrollActive = false;
		ClipContents = true;
		_lineBox = Size.Y;

		Resized += ScheduleFit;
		SetProcess(false);
		ScheduleFit();
	}

	public override void _Process(double delta)
	{
		if (!_fitScheduled)
		{
			SetProcess(false);
			return;
		}

		_fitScheduled = false;
		SetProcess(false);
		ApplyBestFit();
	}

	public override void _Notification(int what)
	{
		if (what == NotificationThemeChanged && IsNodeReady() && !_isApplyingFontSize)
		{
			ScheduleFit();
		}
	}

	public void SetContent(string? content)
	{
		Text = content ?? string.Empty;
		ScheduleFit();
	}

	private void ScheduleFit()
	{
		if (!_active || !IsInsideTree())
		{
			return;
		}

		_fitScheduled = true;
		SetProcess(true);
	}

	private void ApplyBestFit()
	{
		if (Size.X <= 0 || Size.Y <= 0)
		{
			return;
		}

		var minimum = FitMinimumFontSize;
		var maximum = Math.Max(minimum, FitMaximumFontSize);
		if (WrappedHeight != null) AutowrapMode = TextServer.AutowrapMode.Off;
		var bestFit = minimum;
		var lowerBound = minimum;
		var upperBound = maximum;

		while (lowerBound <= upperBound)
		{
			var candidate = lowerBound + ((upperBound - lowerBound) / 2);
			ApplyFontSize(candidate);

			if (GetContentWidth() <= Size.X && GetContentHeight() <= (WrappedHeight != null ? _lineBox : Size.Y))
			{
				bestFit = candidate;
				lowerBound = candidate + 1;
			}
			else
			{
				upperBound = candidate - 1;
			}
		}

		ApplyFontSize(bestFit);
		if (WrappedHeight != null)
		{
			bool wrap = GetContentWidth() > Size.X || GetContentHeight() > _lineBox;
			if (wrap) AutowrapMode = TextServer.AutowrapMode.WordSmart;
			WrappedHeight(wrap ? Math.Max(_lineBox, GetContentHeight() + 8) : _lineBox);
		}
	}

	private void ApplyFontSize(int fontSize)
	{
		if (_appliedFontSize == fontSize)
		{
			return;
		}

		_isApplyingFontSize = true;
		try
		{
			AddThemeFontSizeOverride("normal_font_size", fontSize);
			AddThemeFontSizeOverride("bold_font_size", fontSize);
			AddThemeFontSizeOverride("italics_font_size", fontSize);
			AddThemeFontSizeOverride("bold_italics_font_size", fontSize);
			AddThemeFontSizeOverride("mono_font_size", fontSize);
			_appliedFontSize = fontSize;
		}
		finally
		{
			_isApplyingFontSize = false;
		}
	}
}
