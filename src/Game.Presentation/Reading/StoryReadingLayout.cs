namespace Game.Presentation.Reading;

// Heights are in the original 1920 x 1080 design canvas, before viewport scaling.
public static class StoryReadingLayout
{
    public static (int Prompt, int ListTop, int ListHeight) Choice(int measured, bool bold)
    {
        int top = bold ? 128 : 126;
        int bottom = bold ? 842 : 866;
        int prompt = Math.Clamp(measured, bold ? 67 : 152, 288) + 12;
        int list = top + prompt + 12;
        return (prompt, list, bottom - list);
    }

    public static int LeafStep(int viewport) => Math.Max(1, (int)(viewport * 85L / 100));

    public static (int Current, int Total) Leaves(int offset, int content, int viewport)
    {
        int end = Math.Max(0, Math.Max(0, content) - Math.Max(1, viewport));
        int step = LeafStep(viewport);
        int total = 1 + (int)Math.Ceiling((double)end / step);
        return (offset >= end ? total : 1 + Math.Max(0, offset) / step, total);
    }

    public static int Turn(int offset, int content, int viewport, bool forward)
    {
        int end = Math.Max(0, Math.Max(0, content) - Math.Max(1, viewport));
        int step = LeafStep(viewport);
        int position = Math.Clamp(offset, 0, end);
        if (forward) return (int)Math.Min(end, (position / step + 1L) * step);
        return Math.Max(0, (position - 1) / step * step);
    }
}
