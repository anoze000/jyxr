using System.Text.Json.Serialization;

namespace Game.Application.Mods;

/// <summary>Optional presentation only. Measurements use the original centred 1920 × 1080 canvas.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TitleStyle
{
    public string? Background { get; init; }
    public string? Logo { get; init; }
    public bool ShowLogo { get; init; } = true;
    public int LogoX { get; init; } = 960;
    public int LogoY { get; init; } = 252;
    public int LogoWidth { get; init; } = 1260;
    public int LogoHeight { get; init; } = 290;
    public string? ButtonTexture { get; init; }
    public string? ButtonTint { get; init; }
    public string? TextColor { get; init; }
    public int MenuX { get; init; } = 962;
    public int MenuTop { get; init; } = 421;
    public int ButtonWidth { get; init; } = 700;
    public int? ButtonHeight { get; init; }
    public int Spacing { get; init; } = 20;
    public int? FontSize { get; init; }

    public int HeightFor(int count) => ButtonHeight ??
        Math.Min(150, (1080 - MenuTop - Spacing * (count - 1)) / count);

    internal void Validate(string id)
    {
        static bool BadKey(string? value) => value != null &&
            (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl));
        static bool BadColor(string? value) => value != null &&
            (value.Length != 7 || value[0] != '#' || !value.Skip(1).All(char.IsAsciiHexDigit));

        if (BadKey(Background) || BadKey(Logo) || BadKey(ButtonTexture))
            throw new InvalidOperationException($"「{id}」titleStyle 的图片键不能为空或包含控制字符。");
        if (BadColor(ButtonTint) || BadColor(TextColor))
            throw new InvalidOperationException($"「{id}」titleStyle 颜色必须为 #RRGGBB。");
        if (ButtonWidth is < 160 or > 1920 || MenuX < (ButtonWidth + 1) / 2 || MenuX > 1920 - (ButtonWidth + 1) / 2 ||
            MenuTop is < 0 or > 1080 || ButtonHeight is < 56 or > 360 || Spacing is < 0 or > 100 ||
            FontSize is < 18 or > 100)
            throw new InvalidOperationException($"「{id}」titleStyle 菜单位置、按钮尺寸、字号或间距越界。");
        if (LogoWidth is < 1 or > 1920 || LogoHeight is < 1 or > 1080 ||
            LogoX < (LogoWidth + 1) / 2 || LogoX > 1920 - (LogoWidth + 1) / 2 ||
            LogoY < (LogoHeight + 1) / 2 || LogoY > 1080 - (LogoHeight + 1) / 2)
            throw new InvalidOperationException($"「{id}」titleStyle 题图超出画布。");
    }

    internal void ValidateLayout(int count, bool cornerSwitch, string id)
    {
        int height = HeightFor(count);
        int bottom = MenuTop + count * height + (count - 1) * Spacing;
        if (height < 56 || bottom > 1080 || FontSize > height * 0.65 ||
            (cornerSwitch && MenuX + (ButtonWidth + 1) / 2 > 1666 && bottom > 968 && MenuTop < 1036))
            throw new InvalidOperationException($"「{id}」titleStyle 无法容纳 {count} 个按钮，请调整菜单位置、间距或尺寸。");
    }
}
