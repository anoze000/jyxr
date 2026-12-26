namespace Game.Presentation.Reading;

public readonly record struct InspectionBox(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool Overlaps(InspectionBox other) =>
        X < other.Right && Right > other.X && Y < other.Bottom && Bottom > other.Y;
}

public static class InspectionLayout
{
    // The caller reserves a strip for the mode indicator. Keep the parent and
    // its ancestors readable or explicitly switch to a single navigable window.
    public static InspectionBox Place(int width, int height, InspectionBox anchor, bool panel,
        IReadOnlyList<InspectionBox> parents, out bool single, int fontSize = 20, int lineGap = 4)
    {
        // Reserve room for about the same number of characters at large sizes.
        // The host still uses shaped line heights and a scrollable body.
        int extra = Math.Clamp(fontSize, 20, 64) - 20;
        int w = Math.Min((panel ? 424 : 312) + 10 * extra, width);
        int h = Math.Min((panel ? 310 : 196) + 5 * extra + 3 * (Math.Clamp(lineGap, 4, 24) - 4), height);
        var origin = parents.Count == 0 ? anchor : parents[^1];
        InspectionBox Box(int x, int y) => new(Math.Clamp(x, 0, width - w), Math.Clamp(y, 0, height - h), w, h);
        single = false;
        var below = Box(origin.X, origin.Bottom + 8);
        var above = Box(origin.X, origin.Y - h - 8);
        var right = Box(origin.Right + 8, origin.Y);
        var left = Box(origin.X - 8 - w, origin.Y);
        // A button often has a separate help control immediately to its right.
        foreach (var box in parents.Count == 0 && anchor.Width > anchor.Height
            ? new[] { below, above, right, left } : new[] { right, left, below, above })
            if (!box.Overlaps(anchor) && !parents.Any(box.Overlaps)) return box;
        single = true;
        return Box((width - w) / 2, (height - h) / 2);
    }
}
