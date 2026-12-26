namespace Game.Presentation.Reading;

public static class ReadingMenuBounds
{
    // Menu coordinates use the centered 1920x1080 canvas. Leave the bottom-right
    // return button outside the scroll area even at reduced logical resolutions.
    public static InspectionBox Fit(int width, int height, int center, int top, int desiredWidth)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        int w = Math.Min(width, desiredWidth);
        int x = Math.Clamp((width - 1920) / 2 + center - w / 2, 0, width - w);
        int y = (height - 1080) / 2 + top;
        int bottom = Math.Min(height, (height + 1080) / 2);
        if (x + w > width - 254 && (y < height - 44 || height < 1080))
            bottom = Math.Max(1, Math.Min(bottom, height - 112));
        y = Math.Clamp(y, 0, Math.Max(0, bottom - (height < 1080 ? 180 : 1)));
        return new(x, y, w, bottom - y);
    }
}
