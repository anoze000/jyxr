using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI.Battle;

// Advances presentation time only. Neither a finished nor a discarded frame submits a command.
internal sealed partial class BattleFramePlayer : Sprite2D
{
    private MediaFrameChannel? _channel;
    private MediaFrameChannel.Frame? _frame;
    private VisualClip? _clip;
    private string _direction = "";
    private bool _loop;
    private double _remaining;
    private Action? _complete;
    private Func<bool>? _current;

    internal int FrameNumber => _frame?.Selection.Frame ?? 0;
    internal string? ActionName => _clip?.Action;
    internal bool Playing => _frame != null;

    internal bool Play(VisualClip clip, BattleFacing facing, bool loop, Func<bool> current, Action complete)
    {
        Stop();
        foreach (var candidate in clip.Candidates(facing))
        {
            if (!AssetResolver.Media.Frames(clip.Key, clip.Action, candidate.Direction).Any(f => f.Source != null))
                continue;
            _channel ??= new(this);
            _frame = _channel.Start(clip.Key, clip.Action, candidate.Direction);
            if (_frame == null) return false;
            _direction = candidate.Direction;
            FlipH = candidate.Flip;
            ZIndex = clip.Layer;
            _clip = clip;
            _loop = loop;
            _complete = complete;
            _current = current;
            _remaining = 0;
            ShowFrame();
            SetProcess(true);
            return true;
        }
        return false;
    }

    private void ShowFrame()
    {
        var row = _frame!.Selection;
        _remaining += row.Milliseconds;
        // A missing frame retains its duration. Hold the previous image or the next
        // available one for a missing prefix. Never retain another clip's texture.
        if (_frame.Texture != null || Texture == null)
        {
            Texture = _frame.Texture;
            if (Texture == null)
            {
                var first = AssetResolver.Media.Frames(row.Key, row.Action!, _direction).First(f => f.Source != null);
                Texture = AssetResolver.LoadFrame(row.Key, row.Action!, _direction, first.Frame);
            }
        }
        double x = (double)_clip!.X + row.AnchorX;
        Position = new Vector2((float)(FlipH ? -x : x), (float)((double)_clip.Y + row.AnchorY));
        Visible = Texture != null;
    }

    public override void _Process(double delta)
    {
        if (_frame == null) return;
        if (_current?.Invoke() != true || _channel?.IsCurrent != true)
        {
            Finish();
            return;
        }
        _remaining -= delta * 1000;
        // Bound the work after a stall, including 1ms loops.
        for (int i = 0; _remaining <= 0 && i < 64; i++)
        {
            if (!_channel.TryAdvance(_frame, out var next))
            {
                Finish();
                return;
            }
            if (next == null && _loop) next = _channel.Start(_clip!.Key, _clip.Action, _direction);
            if (next == null)
            {
                Finish();
                return;
            }
            _frame = next;
            ShowFrame();
        }
        _remaining = Math.Max(0, _remaining);
    }

    private void Finish()
    {
        var completed = _complete;
        Stop();
        completed?.Invoke();
    }

    internal void Stop()
    {
        SetProcess(false);
        _channel?.Stop();
        _clip = null;
        _frame = null;
        _complete = null;
        _current = null;
        Texture = null;
        Visible = false;
    }

    public override void _ExitTree() => Stop();
}
