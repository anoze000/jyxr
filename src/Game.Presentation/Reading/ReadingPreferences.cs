using Game.Core.Definitions;

namespace Game.Presentation.Reading;

public enum ReadingPalette { Original, Night, Contrast }
public enum HoverTiming { Authored, Immediate, Delayed, Manual }
public enum InspectionGesture { None, Pin, Continuous }

// Null size/spacing means inherit the actual control's theme, including MOD skins.
public sealed record ReadingMetrics(int? Size = null, int? Gap = null)
{
    internal ReadingMetrics Normalize() => new(Size is >= 16 and <= 64 ? Size : null,
        Gap is >= 0 and <= 24 ? Gap : null);
}

public sealed record ReadingPreferences
{
    public static ReadingPreferences Default { get; } = new();
    public ReadingMotion Motion { get; init; } = new();
    public ReadingMetrics Body { get; init; } = new();
    public ReadingMetrics Option { get; init; } = new();
    public ReadingMetrics Hint { get; init; } = new();
    public ReadingPalette Palette { get; init; }
    public bool ReadableFont { get; init; }
    public int? CharactersPerSecond { get; init; }
    public HoverTiming Hover { get; init; }
    public int DelayMs { get; init; } = 500;
    public string Pin { get; init; } = "T";
    public string Continuous { get; init; } = "Shift+T";
    public CheckDisclosure Detail { get; init; } = CheckDisclosure.Band;

    public ReadingMetrics Metrics(ReadingLayout layout) => layout switch
    {
        ReadingLayout.Body => Body,
        ReadingLayout.Label => Option,
        _ => Hint
    };

    // Keep navigation, numeric shortcuts, modifiers, text editing and system keys out of this domain.
    private static bool Valid(string? key) => key is [>= 'A' and <= 'Z'] ||
        key is { Length: 7 } && key.StartsWith("Shift+", StringComparison.Ordinal) && key[^1] is >= 'A' and <= 'Z';

    [System.Text.Json.Serialization.JsonIgnore]
    public bool KeysValid => Valid(Pin) && Valid(Continuous) && Pin != Continuous;

    public InspectionGesture Match(char letter, bool shift)
    {
        if (letter is < 'A' or > 'Z' || !KeysValid) return InspectionGesture.None;
        bool Matches(string key) => (key.Length > 1) == shift && key[^1] == letter;
        return Matches(Continuous) ? InspectionGesture.Continuous :
            Matches(Pin) ? InspectionGesture.Pin : InspectionGesture.None;
    }

    public ReadingPreferences Normalize() => this with
    {
        Motion = Motion ?? new(),
        Body = Body?.Normalize() ?? new(),
        Option = Option?.Normalize() ?? new(),
        Hint = Hint?.Normalize() ?? new(),
        CharactersPerSecond = CharactersPerSecond is >= 1 and <= 120 ? CharactersPerSecond : null,
        Palette = Enum.IsDefined(Palette) ? Palette : default,
        Hover = Enum.IsDefined(Hover) ? Hover : default,
        DelayMs = DelayMs is >= 50 and <= 3000 ? DelayMs : 500,
        Pin = KeysValid ? Pin : Default.Pin,
        Continuous = KeysValid ? Continuous : Default.Continuous,
        Detail = Enum.IsDefined(Detail) ? Detail : Default.Detail
    };
}
