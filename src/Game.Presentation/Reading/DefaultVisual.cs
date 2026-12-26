using Game.Core.Definitions;

namespace Game.Presentation.Reading;

// Defaults for new components only. An existing title owns its complete skin.
public enum VisualArea { Launcher, Title, Journal, Character, Item, Dialogue, Term, Battle, Document }
public enum VisualFace { Sans, Kai, Brush, Serif }

public sealed record DefaultVisual(
    VisualFace Body, VisualFace Heading, VisualFace Action,
    int Size, int Gap, int CaptionSize,
    string Paper, string Ink, string Accent, string Rule, string Button, string ButtonText,
    bool InkButton = false, bool InlineAction = false)
{
    public const int Inset = 24;
    public const int ActionGap = 18;

    public static DefaultVisual? Select(VisualArea area, ReadingPreferences? preference = null, string? locale = null)
    {
        if (area == VisualArea.Title) return null;
        var style = area switch
        {
            VisualArea.Launcher => new DefaultVisual(VisualFace.Sans, VisualFace.Serif, VisualFace.Serif,
                28, 8, 40, "101D20", "F4EDDB", "EFC178", "917957", "DCB57C", "211914"),
            VisualArea.Journal or VisualArea.Character or VisualArea.Item => Book with { InkButton = true },
            VisualArea.Document => Book with { InlineAction = true },
            VisualArea.Term => new DefaultVisual(VisualFace.Kai, VisualFace.Brush, VisualFace.Kai,
                28, 8, 36, "F7F4E9", "1D3335", "963124", "477472", "234C4B", "FFF1CF", InlineAction: true),
            VisualArea.Dialogue or VisualArea.Battle => new DefaultVisual(
                area == VisualArea.Dialogue ? VisualFace.Kai : VisualFace.Sans, VisualFace.Brush, VisualFace.Brush,
                area == VisualArea.Dialogue ? 38 : 28, area == VisualArea.Dialogue ? 12 : 6, 38,
                "251F1E", "FFF1D1", "FFCE73", "B08A60", "191511", "FFF1CF", true),
            _ => throw new ArgumentOutOfRangeException(nameof(area))
        };
        // The display brush lacks many traditional forms. Switch the whole caption, not individual glyphs.
        var tag = LanguageTag.TryNormalize(locale);
        if (tag is "zh-TW" or "zh-HK" or "zh-MO" or "zh-Hant" ||
            tag?.StartsWith("zh-Hant-", StringComparison.Ordinal) == true)
            style = style with
            {
                Heading = style.Heading == VisualFace.Brush ? VisualFace.Kai : style.Heading,
                Action = style.Action == VisualFace.Brush ? VisualFace.Kai : style.Action
            };
        if (preference == null || area is VisualArea.Launcher or VisualArea.Battle) return style;
        var prefs = preference.Normalize();
        var metrics = area == VisualArea.Term ? prefs.Hint : prefs.Body;
        style = style with
        {
            Body = prefs.ReadableFont ? VisualFace.Sans : style.Body,
            Size = metrics.Size ?? style.Size,
            Gap = metrics.Gap ?? style.Gap
        };
        return prefs.Palette switch
        {
            ReadingPalette.Contrast => style with
            {
                Paper = "000000", Ink = "FFFFFF", Accent = "FFF194", Rule = "FFFFFF",
                Button = "000000", ButtonText = "FFFFFF", InkButton = false, InlineAction = false
            },
            ReadingPalette.Night => style with
            {
                Paper = "191C21", Ink = "EDD9B1", Accent = "FFD48B", Rule = "B69870",
                Button = "342F29", ButtonText = "FFF1CF", InkButton = false, InlineAction = false
            },
            _ => style
        };
    }

    private static readonly DefaultVisual Book = new(VisualFace.Kai, VisualFace.Brush, VisualFace.Brush,
        34, 10, 46, "F0DFBB", "2B2420", "923725", "876234", "234341", "FFF1CF");
}
