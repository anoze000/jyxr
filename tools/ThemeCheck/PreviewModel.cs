using System.Text.Json;
using System.Text.Json.Serialization;

namespace Game.Tools;

// The preview launcher stages documents separately. The host never accepts
// paths for screenshots, script names, expressions or arbitrary scene names.
public sealed record PreviewShot(
    string Page, string? Sample = null, string Locale = "zh-Hans",
    int Width = 1920, int Height = 1080, string? Layout = null,
    string? Control = null, string State = "normal", string? Theme = null)
{
    public static readonly IReadOnlyDictionary<string, string[]> Samples =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["title"] = ["original", "author"],
            ["launcher"] = ["library"],
            ["themes"] = ["launcher"],
            ["inventory"] = ["empty", "full"],
            ["roster"] = ["leader"],
            ["dialogue"] = ["long"],
            ["inspector"] = ["three"],
            ["battle"] = ["mixed", "healthy"],
            ["settings"] = ["display"],
            ["system"] = ["menu"],
            ["saves"] = ["load", "save", "delete"],
            ["settlement"] = ["loot", "empty", "loss"],
            ["defeat"] = ["retry"],
            ["ending"] = ["credits"],
            ["confirm"] = ["warning", "danger"],
            ["hint"] = ["long"],
            ["toast"] = ["tones"]
        };

    [JsonIgnore]
    public bool Front => Page is "launcher" or "themes";

    public PreviewShot Validate()
    {
        if (Page == null || !Samples.TryGetValue(Page, out var samples))
            throw new InvalidDataException($"未知预览页面：{Page}");
        if (Sample != null && !samples.Contains(Sample))
            throw new InvalidDataException($"{Page} 不支持样例 {Sample}，可选 {string.Join(", ",samples)}");
        if (Locale is not ("zh-Hans" or "zh-Hant") && !(Front && Locale == "en"))
            throw new InvalidDataException($"当前样例不支持语言 {Locale}。");
        if (Width is < 640 or > 4096 || Height is < 480 or > 2400)
            throw new InvalidDataException("截图范围 640×480 至 4096×2400。");
        if (State is not ("normal" or "focus" or "hover" or "disabled") ||
            (State == "normal") != (Control == null) || Control is { Length: > 300 } ||
            Control != null && string.IsNullOrWhiteSpace(Control) ||
            Control?.Split('/').Any(s => s is "" or "." or "..") == true)
            throw new InvalidDataException("focus / hover / disabled 需要唯一控件名或页内相对路径。");
        bool author = Page == "title" && Sample == "author";
        if (Layout != null && (!author && Page is not ("inventory" or "roster") || string.IsNullOrWhiteSpace(Layout)))
            throw new InvalidDataException("当前布局样例仅支持 inventory、roster 或 title / author。");
        if (Theme != null && (string.IsNullOrWhiteSpace(Theme) || Page == "title" && !author))
            throw new InvalidDataException("此页仅支持原生基线或缺少主题来源。");
        return this with { Sample = Sample ?? samples[0] };
    }

    public static PreviewShot[] Parse(string json)
    {
        var rows = JsonSerializer.Deserialize<PreviewShot[]>(json, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase, AllowDuplicateProperties = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true, MaxDepth = 8
        });
        if (rows is not { Length: > 0 and <= 64 } || rows.Any(row => row == null))
            throw new InvalidDataException("每批需要 1 至 64 个预览请求。");
        return rows.Select(r => r.Validate()).ToArray();
    }
}

public readonly record struct PixelBox(int X, int Y, int Width, int Height)
{
    public bool HasArea => Width > 0 && Height > 0;
    public PixelBox Clip(PixelBox area)
    {
        int x = Math.Max(X, area.X), y = Math.Max(Y, area.Y);
        return new(x, y, Math.Max(0, Math.Min(X + Width, area.X + area.Width) - x),
            Math.Max(0, Math.Min(Y + Height, area.Y + area.Height) - y));
    }

    public bool Fits(PixelBox outer, int tolerance = 1) =>
        X >= outer.X - tolerance && Y >= outer.Y - tolerance &&
        X + Width <= outer.X + outer.Width + tolerance && Y + Height <= outer.Y + outer.Height + tolerance;
}

public sealed record PreviewFinding(string Code, string Path, string Detail, string? Other = null);

public static class PreviewRules
{
    public static bool Overflows(float measured, float available) => measured > available + 1;

    // Follow actual Tab destinations, not sibling order. A valid isolated ring
    // can be intentional in a modal, so callers choose the focus group.
    public static IEnumerable<string> Unreachable(IReadOnlyDictionary<string, string?> next, string? start)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (start != null && seen.Add(start) && next.TryGetValue(start, out var to)) start = to;
        return next.Keys.Where(k => !seen.Contains(k));
    }
}
