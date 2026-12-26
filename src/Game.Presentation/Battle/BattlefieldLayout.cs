using Game.Core.Model;

namespace Game.Presentation.Battle;

/// <summary>The design canvas expands from 1920×1080. Coordinates here are canvas units, not device pixels.</summary>
public readonly record struct BattlefieldLayout(float Left, float Top, float Zoom)
{
    public const int Header = 132;
    public const int Actions = 204;
    public const int LogWidth = 484;
    public const int LogTab = 68;
    // A sprite and its name extend above the first row. Leave room for meters under the last.
    public const int Headroom = 148;
    public const int Footroom = 36;

    public static BattlefieldLayout Fit(float width, float height, float boardWidth, float boardHeight, bool log)
    {
        float left = log ? LogWidth : LogTab;
        float freeWidth = width - left - LogTab;
        float freeHeight = height - Header - Actions;
        if (!float.IsFinite(width) || !float.IsFinite(height) || !float.IsFinite(boardWidth) || !float.IsFinite(boardHeight) ||
            freeWidth <= 0 || freeHeight <= 0 || boardWidth <= 0 || boardHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "A visible board needs a positive play area.");
        float zoom = Math.Min(1f, Math.Min(freeWidth / boardWidth, freeHeight / (boardHeight + Headroom + Footroom)));
        return new(left + (freeWidth - boardWidth * zoom) / 2,
            Header + (freeHeight - (boardHeight + Footroom - Headroom) * zoom) / 2, zoom);
    }
}

/// <summary>One source of truth for board painting, anchors and local pointer hits.</summary>
public readonly record struct CellLayout(int Columns, int Rows, int CellWidth, int CellHeight, int Gap)
{
    public int Width => Columns * (CellWidth + Gap) - Gap;
    public int Height => Rows * (CellHeight + Gap) - Gap;
    public int Left(int column) => column * (CellWidth + Gap);
    public int Top(int row) => row * (CellHeight + Gap);

    public bool TryHit(float x, float y, out GridPosition position)
    {
        position = default;
        // Canvas inverse transforms can put an integer edge one or two float steps
        // inside its neighbour (e.g. 1644 becomes 1643.9999 at 73% scale).
        static float Align(float value)
        {
            var edge = MathF.Round(value);
            return MathF.Abs(value - edge) <= .00025f ? edge : value;
        }
        if (x < 0 || y < 0) return false;
        x = Align(x);
        y = Align(y);
        if (!(x >= 0 && x < Width && y >= 0 && y < Height)) return false;
        var column = (int)(x / (CellWidth + Gap));
        var row = (int)(y / (CellHeight + Gap));
        if (x >= Left(column) + CellWidth || y >= Top(row) + CellHeight) return false;
        position = new(column, row);
        return true;
    }
}
