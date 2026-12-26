using Game.Core.Definitions;

namespace Game.Presentation.Reading;

// A source is a particular occurrence, not the word on screen. An ancestor
// comparison ignores the occurrence but includes the optional object identity.
public sealed record InspectionTarget(ReadingTerm Term, object? Instance, string Caption,
    ReadingInspection Options, Func<ReadingLine?> Read, InspectionLayer? Parent = null);

public sealed class InspectionLayer(InspectionTarget source, ReadingLine line, bool pinned)
{
    public InspectionTarget Source { get; } = source;
    public ReadingLine Line { get; internal set; } = line;
    public bool Pinned { get; internal set; } = pinned;
}

public sealed class ReadingInspector
{
    public const int Limit = 6;
    public const int TransitMs = 240;
    private readonly List<InspectionLayer> _layers = [];
    private InspectionTarget? _hover;
    private double _elapsed, _away;
    private bool _pending;
    private InspectionTarget? _summary;
    private double _noticeMs;
    public IReadOnlyList<InspectionLayer> Layers => _layers;
    public bool Continuous { get; private set; }
    public bool Automatic { get; set; } = true;
    public int? DelayOverrideMs { get; set; }
    public string? SummaryText { get; private set; }
    public string? Notice { get; private set; }

    public void Configure(ReadingPreferences preferences)
    {
        Hover(null);
        Automatic = preferences.Hover != HoverTiming.Manual;
        DelayOverrideMs = preferences.Hover switch
        {
            HoverTiming.Immediate => 0,
            HoverTiming.Delayed => preferences.DelayMs,
            _ => null
        };
    }

    public void Hover(InspectionTarget? target)
    {
        if (ReferenceEquals(target, _hover)) return;
        _hover = target;
        _elapsed = 0;
        _pending = !Continuous && Automatic && target?.Options.DelayMs != null;
    }

    // inside is the window under the pointer, including its non-link area.
    public void Advance(double milliseconds, InspectionLayer? inside = null)
    {
        if (Notice != null && (_noticeMs -= milliseconds) <= 0) ClearNotice();
        if (_pending && _hover?.Options.DelayMs is int delay && Automatic &&
            (_elapsed += milliseconds) >= (DelayOverrideMs ?? delay))
        {
            _pending = false;
            var pending = _hover;
            if (pending.Parent != null) Refresh();
            Open(pending, false);
        }
        int keep = Math.Max(_layers.IndexOf(inside!), _layers.IndexOf(_hover?.Parent!));
        for (int i = 0; i < _layers.Count; i++)
            if (_layers[i].Pinned || ReferenceEquals(_layers[i].Source, _hover)) keep = Math.Max(keep, i);
        if (keep == _layers.Count - 1) _away = 0;
        else if ((_away += milliseconds) >= TransitMs) Trim(keep + 1);
    }

    public void Inspect(InspectionTarget? target, bool toggle = false)
    {
        _pending = false;
        ClearNotice();
        _noticeMs = 2800;
        if (target == null) { Notice = "暂无公开说明"; return; }
        Refresh();
        Open(target, true, toggle);
    }

    private void Open(InspectionTarget target, bool manual, bool toggle = false)
    {
        int level = target.Parent == null ? 0 : _layers.IndexOf(target.Parent) + 1;
        if (target.Parent != null && level == 0) return;
        if (!manual && _layers.Skip(level).Any(l => l.Pinned)) return;
        var line = target.Read();
        if (line == null || line.Diagnostic != null)
        {
            if (manual) { ClearNotice(); Notice = "暂无公开说明"; }
            return;
        }
        if (level < _layers.Count && ReferenceEquals(_layers[level].Source, target))
        {
            if (manual)
            {
                Trim(level + 1);
                _layers[level].Pinned = !toggle || !_layers[level].Pinned;
            }
            return;
        }
        int ancestor = _layers.FindIndex(0, level, layer =>
            layer.Source.Term == target.Term && Equals(layer.Source.Instance, target.Instance));
        if (ancestor >= 0)
        {
            if (manual)
            {
                Trim(ancestor + 1);
                _layers[ancestor].Pinned = true;
            }
            return;
        }
        if (level >= Limit)
        {
            if (manual)
            {
                _summary = target;
                Summary(line);
            }
            return;
        }
        Trim(level);
        _layers.Add(new(target, line, manual));
    }

    private void ClearNotice()
    {
        _summary = null;
        SummaryText = null;
        Notice = null;
    }

    private void Summary(ReadingLine line)
    {
        var plain = line.PlainText.ReplaceLineEndings(" ");
        int end = 0;
        for (int i = 0; end < plain.Length && i < 36; i++)
            end += System.Globalization.StringInfo.GetNextTextElementLength(plain, end);
        string text = plain[..end];
        SummaryText = text;
        Notice = $"已达 {Limit} 层 · {text}…";
    }

    public void Refresh()
    {
        for (int i = 0; i < _layers.Count; i++)
        {
            var layer = _layers[i];
            if (layer.Source.Read() is not { Diagnostic: null } line)
            {
                Trim(i);
                return;
            }
            layer.Line = line;
        }
        if (_summary != null)
        {
            if (_summary.Read() is { Diagnostic: null } summary) Summary(summary);
            else ClearNotice();
        }
    }

    public void TogglePin(InspectionLayer layer)
    {
        if (!_layers.Contains(layer)) return;
        _pending = false;
        _away = 0;
        layer.Pinned = !layer.Pinned;
    }

    public void Close(InspectionLayer layer)
    {
        int index = _layers.IndexOf(layer);
        if (index < 0) return;
        _pending = false;
        Trim(index);
    }

    public void Scroll(InspectionLayer? container)
    {
        Hover(null);
        int start = container == null ? 0 : _layers.IndexOf(container) + 1;
        while (_layers.Count > start && !_layers[^1].Pinned) Trim(_layers.Count - 1);
    }

    private void Trim(int count)
    {
        _away = 0;
        ClearNotice();
        if (count >= _layers.Count) return;
        _layers.RemoveRange(count, _layers.Count - count);
        if (_hover?.Parent is { } parent && !_layers.Contains(parent)) Hover(null);
    }

    public void Back()
    {
        if (_layers.Count > 0) Close(_layers[^1]);
        else Reset();
    }

    public void ToggleMode()
    {
        bool entering = !Continuous;
        Reset();
        Continuous = entering;
    }

    public void Reset()
    {
        Hover(null);
        Trim(0);
        Continuous = false;
    }
}
