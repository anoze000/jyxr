using System.Collections.Frozen;
using System.Text.Json;

namespace Game.Content.Themes;

[Flags]
public enum VisualState { Normal = 0, Selected = 1, Pinned = 2, Hover = 4, Pressed = 8, Focus = 16, Disabled = 32 }

public sealed record ThemeValue(JsonElement Value, string Source, string Target, string State, string? Condition);

public sealed class ControlStyle
{
    public IReadOnlyDictionary<string, ThemeValue> Values { get; }
    public VisualState State { get; }
    public bool Contrast { get; }
    public int Duration { get; }

    private readonly Dictionary<VisualState, string>? _cues;

    internal ControlStyle(Dictionary<string, ThemeValue> fields, VisualState state, bool contrast, bool reduceMotion,
        Dictionary<VisualState, string>? cues)
    {
        Values = fields.ToFrozenDictionary(StringComparer.Ordinal);
        State = state;
        Contrast = contrast;
        _cues = cues;
        Duration = reduceMotion || contrast || state.HasFlag(VisualState.Disabled) ? 0 : Number("transitionMs") ?? 0;
    }

    public string? Text(string field) => Values.GetValueOrDefault(field)?.Value.GetString();
    public int? Number(string field) => Values.GetValueOrDefault(field)?.Value.GetInt32();

    // No sound on initial paint, refresh, changing theme, leaving a state or
    // returning to a still-held lower state. At most one cue per transition.
    public string? EnterSound(VisualState previous)
    {
        if (_cues == null) return null;
        var entered = State & ~previous;
        foreach (var bit in ThemeCascade.CuePriority)
            if ((entered & bit) != 0 && _cues.TryGetValue(bit, out var sound)) return sound;
        return null;
    }
}

/// <summary>A sparse cascade for a single immutable theme. Absent fields belong to the live control.</summary>
public sealed class ThemeCascade(SimpleTheme theme)
{
    private static readonly (string Key, VisualState State)[] States = ThemeCatalog.Cascade.GetProperty("states")
        .EnumerateArray().Select(x => (x.GetString()!, Enum.Parse<VisualState>(x.GetString()!, true))).ToArray();
    private static readonly string[] Flags = ThemeCatalog.Cascade.GetProperty("flags")
        .EnumerateArray().Select(x => x.GetString()!).ToArray();
    internal static readonly IReadOnlyList<VisualState> CuePriority = States.Select(x => x.State).Reverse().ToArray();

    public SimpleTheme Theme => theme;

    public static VisualState Normalize(VisualState state) => state.HasFlag(VisualState.Disabled)
        ? state & ~(VisualState.Hover | VisualState.Pressed | VisualState.Focus) : state;

    public static void RequirePage(ThemeScope scope, string page)
    {
        if (!ThemeCatalog.TryTarget(page, scope, out var target) || !target.GetProperty("level").ValueEquals("page"))
            throw new ArgumentException($"页面 {page} 不属于 {scope}。");
    }

    public static void RequireTarget(ThemeScope scope, string page, string component, string? control)
    {
        RequirePage(scope, page);
        if (!ThemeCatalog.TryTarget("component." + component, scope, out var role))
            throw new ArgumentException($"组件 {component} 不属于 {scope}。");
        if (control == null) return;
        if (!control.StartsWith(page + ".", StringComparison.Ordinal) ||
            !ThemeCatalog.TryTarget(control, scope, out var item) || !item.GetProperty("level").ValueEquals("control") ||
            !(role.GetProperty("profile").ValueEquals(item.GetProperty("profile").GetString()) ||
              component == "panel" && item.GetProperty("profile").ValueEquals("card")))
            throw new ArgumentException($"控件 {control} 与 {page} / {component} 不匹配。");
    }

    public ControlStyle Resolve(string page, string component, string? control = null, VisualState state = default,
        IReadOnlySet<string>? flags = null, bool contrast = false, bool reduceMotion = false)
    {
        RequireTarget(theme.Scope, page, component, control);
        state = Normalize(state);
        var root = theme.Document;
        var parent = default(JsonElement);
        if (root.TryGetProperty("inheritance", out var inheritance)) inheritance.TryGetProperty(page, out parent);
        bool Inherit(string name) => parent.ValueKind switch
        {
            JsonValueKind.String => parent.ValueEquals("all"),
            JsonValueKind.Array => parent.EnumerateArray().Any(x => x.ValueEquals(name)),
            _ => true
        };
        var fields = new Dictionary<string, ThemeValue>(StringComparer.Ordinal);
        Dictionary<VisualState, string>? cues = null;
        var role = "component." + component;
        var local = page + ":" + component;
        ThemeCatalog.TryTarget(role, theme.Scope, out var target);
        var allowed = ThemeCatalog.States(target).GetProperty("normal");
        var styles = root.GetProperty("styles");
        root.TryGetProperty("feedback", out var feedback);
        root.TryGetProperty("conditions", out var conditions);

        foreach (var (key, bit) in States)
        {
            if (bit != VisualState.Normal && (state & bit) == 0) continue;
            Layer("global", true);
            Layer(role, true);
            Layer(page, false);
            Layer(local, false);
            if (control != null) Layer(control, false);

            void Layer(string selector, bool upper)
            {
                Merge(styles, null);
                Merge(feedback, null);
                if (flags is { Count: > 0 } && conditions.ValueKind == JsonValueKind.Object)
                    foreach (var condition in Flags)
                        if (flags.Contains(condition) && conditions.TryGetProperty(condition, out var rows))
                            Merge(rows, condition);

                void Merge(JsonElement rows, string? condition)
                {
                    if (rows.ValueKind != JsonValueKind.Object || !rows.TryGetProperty(selector, out var rules) ||
                        !rules.TryGetProperty(key, out var values)) return;
                    foreach (var value in values.EnumerateObject())
                    {
                        if (upper && !Inherit(value.Name)) continue;
                        if ((selector == "global" || selector == page) && value.Name != "transitionMs" &&
                            !allowed.EnumerateArray().Any(x => x.ValueEquals(value.Name))) continue;
                        fields[value.Name] = new(value.Value, theme.Source, selector, key, condition);
                        if (value.Name == "sound") (cues ??= [])[bit] = value.Value.GetString()!;
                    }
                }
            }
        }
        return new(fields, state, contrast, reduceMotion, cues);
    }
}
