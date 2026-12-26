using Game.Content.Loading;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Game.Content.Themes;

// Geometry in author units. Canvas children use one local coordinate space for paint and picking.
public readonly record struct PagePoint(int X, int Y);
public readonly record struct PageRect(int X, int Y, int Width, int Height);
public sealed record PagePart(string Id, string Kind, string? Field, string? Action, string? Slot,
    IReadOnlyList<PagePart> Children, PageRect Box, IReadOnlyList<PagePoint> Polygon,
    int Columns, int PageSize, int Gap, int Weight, string Fit, int Alpha, PageBinding? Binding = null);
public sealed record PageLayout(string Theme, string Page, string Owner, string Location,
    PagePart Root, int Inset, int CollapseAt, string Version = "1.0");

internal static class PageLayoutLoader
{
    private sealed record Row(string Theme, string Page, string Version, string Root,
        Dictionary<string, Part> Nodes, int Inset = 20, int CollapseAt = 720);
    private sealed record Part(string Kind, string[]? Children = null, string? Field = null,
        string? Action = null, string? Slot = null, int[]? Rect = null, int[]? Size = null,
        string? Anchor = null, int[][]? Polygon = null, int? Columns = null, int? PageSize = null,
        int? Gap = null, int? Weight = null, string? Fit = null, int? Alpha = null,
        JsonElement Bind = default, string? Capability = null, string? Fallback = null);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 20
    };

    internal static List<PageLayout> Read(IReadOnlyList<ModContentInput> inputs,
        Dictionary<(string Theme, string Slot), ThemeResource> resources, InMemoryContentRepository repository,
        List<ContentOrigin> origins, List<ContentLoadWarning> warnings)
    {
        var result = new List<PageLayout>();
        foreach (var input in inputs)
        {
            string path = Path.Combine(input.DataDirectoryPath, "ui-pages.json");
            if (!File.Exists(path)) continue;
            if (!input.EnablePages) throw new ContentLoadException($"{path} 须本包必选 ui.pages 1.0。");
            Row[]? rows;
            try
            {
                using var file = File.OpenRead(path);
                if (file.Length > 2 * 1024 * 1024) throw new ContentLoadException($"{path} 超过 2 MiB。");
                rows = JsonSerializer.Deserialize<Row[]>(file, Options);
            }
            catch (JsonException e) { throw new ContentLoadException($"{path} {e.Path}: {e.Message}", e); }
            if (rows is not { Length: >= 1 and <= 128 })
                throw new ContentLoadException($"{path} 需要 1～128 个页面。");
            HashSet<(string, string)> seen = [];
            for (int i = 0; i < rows.Length; i++)
            {
                string at = $"{path}[{i}]";
                var row = rows[i];
                if (row == null || row.Version is not ("1.0" or "1.1" or "1.2") || !ThemeCatalog.ValidId(row.Theme) ||
                    row.Page is not ("inventory" or "roster" or "shop" or "title") || !seen.Add((row.Theme, row.Page)))
                    throw new ContentLoadException($"{at} 需要有效版本、主题及同包唯一的 inventory / roster / shop / title 页面。");
                if ((row.Page == "title") != (row.Version == "1.2") || row.Page == "title" && !input.EnableTitlePage)
                    throw new ContentLoadException($"{at} 标题整页须声明 ui.pages 1.2 且使用版本 1.2，其他页沿用既有版本。");
                if (row.Version == "1.1" && !input.EnablePageBindings || row.Page == "shop" && row.Version != "1.1")
                    throw new ContentLoadException($"{at} 需本包必选 ui.pages 1.1 及对应页面版本。");
                var target = $"{row.Theme}:{row.Page}";
                var root = Compile(row, at, slot => resources.GetValueOrDefault((row.Theme, slot)),
                    new(input, repository, row.Page), reason => warnings.Add(new(target, input.ModId, input.ModId, reason)));
                if (result.LastOrDefault(p => p.Theme == row.Theme && p.Page == row.Page) is { } old)
                    warnings.Add(new(target, old.Owner, input.ModId, $"页面 {target} 整页替换：{old.Location} → {at}。"));
                origins.Add(new("page", target, "", input.ModId, path, "layout", i));
                result.Add(new(row.Theme, row.Page, input.ModId, at, root, row.Inset, row.CollapseAt, row.Version));
            }
        }
        return result;
    }

    private static PagePart Compile(Row row, string at, Func<string, ThemeResource?> resource,
        PageBindingCompiler compiler, Action<string> warn)
    {
        if (row.Inset is < 0 or > 96 || row.CollapseAt is < 320 or > 2400 || row.Nodes.Count is < 1 or > 128)
            throw new ContentLoadException($"{at} 安全边距 0～96，窄屏阈值 320～2400，节点 1～128 个。");
        bool title = row.Page == "title";
        bool bag = row.Page is "inventory" or "shop";
        int menus = 0;
        HashSet<string> visited = [], reliable = [], fields = [], shortcuts = [];
        int collections = 0;
        var root = Visit(row.Root, 0, null);
        if (visited.Count != row.Nodes.Count)
            throw new ContentLoadException($"{at}.nodes.{row.Nodes.Keys.First(k => !visited.Contains(k))} 不可达。");
        if (title)
        {
            if (menus != 1 || !reliable.Contains("native"))
                throw new ContentLoadException($"{at}.root 标题必须有唯一 menu 和常驻 native 恢复按钮。");
            return root;
        }
        foreach (string key in bag ? new[] { "back", "native", "open" } : ["back", "native"])
            if (!reliable.Contains(key))
                throw new ContentLoadException($"{at}.root 缺少布局流中可达的 {key} 按钮，不能仅依赖画布。");
        foreach (var action in shortcuts)
            if (!reliable.Contains(action)) throw new ContentLoadException($"{at}.root 热区 {action} 缺少等价的流式按钮。");
        if (bag ? collections != 1 : !fields.Contains("name"))
            throw new ContentLoadException($"{at}.root 背包或商店需要一个 collection；人物页需要姓名。");
        return root;

        PagePart Visit(string id, int depth, PageRect? parent)
        {
            string where = $"{at}.nodes.{id}";
            ContentLoadException Fail(string why) => new($"{where}：{why}。");
            if (!ThemeCatalog.ValidId(id) || !row.Nodes.TryGetValue(id, out var n) || n == null)
                throw Fail("无效节点或引用");
            if (!visited.Add(id)) throw Fail("循环或重复挂载");
            if (depth > 12) throw Fail("层数超过限制");
            bool bound = n.Bind.ValueKind != JsonValueKind.Undefined;
            if (title)
            {
                // The title menu is the only authority for navigation, actions and conditions.
                if (bound || n.Kind is not ("row" or "column" or "menu" or "button" or "canvas" or "image") ||
                    n.Kind == "button" && n.Action != "native")
                    throw Fail("标题只允许布局、图片、真实菜单和 native 恢复按钮");
                if (n.Kind == "menu") menus++;
            }
            if (row.Version != "1.1" && (bound || n.Kind is "widget" or "rich"))
                throw Fail("需要 ui.pages 1.1");
            if (n.Kind == "widget")
            {
                if (parent != null || n.Capability == null || !ThemeCatalog.ValidId(n.Capability) ||
                    n != new Part("widget", Capability: n.Capability, Fallback: n.Fallback))
                    throw Fail("专用控件仅支持流式位置、能力标识和声明式退路");
                if (n.Fallback == null) throw Fail($"当前不支持 {n.Capability}，缺少 fallback");
                warn($"{where} 不支持 {n.Capability}，使用 {n.Fallback}。");
                return Visit(n.Fallback, depth + 1, null);
            }
            if (n.Capability != null || n.Fallback != null || n.Kind == "rich" && !bound ||
                bound && (n.Kind is not ("rich" or "button") || n.Action is "native" or "back"))
                throw Fail("只有 rich 和业务按钮可以绑定，返回和恢复必须常驻");
            var binding = bound ? compiler.Compile(n.Bind, n.Kind, where + ".bind") : null;
            bool canvas = n.Kind == "canvas", group = n.Kind is "row" or "column" || canvas;
            bool drawn = parent != null, hot = n.Kind is "hotspot" or "block";
            bool collection = n.Kind == "collection";
            if (!(title && n.Kind == "menu") && n.Kind is not ("row" or "column" or "canvas" or "text" or "portrait" or "image" or
                "button" or "collection" or "detail" or "hotspot" or "block" or "rich"))
                throw Fail("未知组件");
            if (group ? n.Children is not { Length: >= 1 and <= 128 } : n.Children != null)
                throw Fail("容器须有子节点，叶节点不得带 children");
            if (drawn && n.Kind is not ("image" or "portrait" or "text" or "block" or "hotspot") || !drawn && hot)
                throw Fail("画布只支持图像、立绘、文字、遮挡和热区；遮挡与热区仅用于画布");
            if ((drawn || canvas) != (n.Rect != null || n.Size != null) || drawn != (n.Rect != null) ||
                canvas != (n.Size != null) || n.Anchor != null && !drawn ||
                n.Fit != null && (!canvas || n.Fit is not ("contain" or "cover")))
                throw Fail("请检查 rect、size、anchor 与 fit");
            var box = default(PageRect);
            if (canvas)
            {
                if (n.Size is not [>= 64 and <= 8192, >= 64 and <= 8192]) throw Fail("画布尺寸非法");
                box = new(0, 0, n.Size[0], n.Size[1]);
            }
            if (parent is PageRect area)
            {
                if (n.Rect is not [>= -8192 and <= 8192, >= -8192 and <= 8192, >= 1 and <= 8192, >= 1 and <= 8192])
                    throw Fail("rect 需要 x、y、宽、高");
                var (x, y) = n.Anchor switch
                {
                    null or "topLeft" => (0, 0), "topRight" => (area.Width - n.Rect[2], 0),
                    "bottomLeft" => (0, area.Height - n.Rect[3]),
                    "bottomRight" => (area.Width - n.Rect[2], area.Height - n.Rect[3]),
                    "center" => ((area.Width - n.Rect[2]) / 2, (area.Height - n.Rect[3]) / 2),
                    _ => throw Fail("未知锚点")
                };
                box = new(x + n.Rect[0], y + n.Rect[1], n.Rect[2], n.Rect[3]);
                if (box.X < 0 || box.Y < 0 || box.X + box.Width > area.Width || box.Y + box.Height > area.Height)
                    throw Fail("超出设计画布");
            }

            if ((n.Kind == "text") != (n.Field != null) ||
                (n.Kind is "hotspot" or "button") != (n.Action != null) ||
                n.Slot != null && !hot && n.Kind != "image" ||
                n.Kind == "image" && n.Slot == null ||
                n.Alpha != null && (!hot || n.Slot == null || n.Alpha is < 1 or > 255) ||
                !hot && n.Polygon != null || !bag && (collection || n.Kind == "detail") ||
                bag && n.Kind == "portrait" || row.Page == "shop" && n.Kind == "detail") throw Fail("字段与组件用途不符");
            if (n.Slot != null)
            {
                var source = resource(n.Slot);
                if (source == null || source.Kind == "sound" ||
                    hot && (!source.Required || source.Kind != "image"))
                    throw Fail($"资源 {n.Slot} 不可用；热区蒙版必须是必需的 image");
            }
            if (n.Field is { } field)
            {
                if (bag ? field is not ("title" or "count" or "selected")
                    : field is not ("name" or "level" or "hp" or "mp" or "xp" or "attack" or "defence"))
                    throw Fail($"未公开的字段 {field}");
                fields.Add(field);
            }
            if (n.Action is { } action)
            {
                if (action is not ("native" or "back") && !(bag && action == "open") &&
                    !(!bag && action is "equipment" or "skills" or "previous" or "next"))
                    throw Fail($"未公开的动作 {action}");
                if (!drawn)
                {
                    if (!reliable.Add(action) && row.Version != "1.0") throw Fail($"重复的动作入口 {action}");
                }
                else shortcuts.Add(action);
            }
            if (n.Columns is < 1 or > 12 || n.PageSize is < 1 or > 100 ||
                !collection && (n.Columns != null || n.PageSize != null) ||
                n.Gap is < 0 or > 64 || n.Gap != null && n.Kind is not ("row" or "column" or "collection") ||
                n.Weight is < 1 or > 20 || drawn && n.Weight != null)
                throw Fail("列数、分页、间距或权重无效");
            if (collection) collections++;
            var points = new List<PagePoint>();
            if (n.Polygon != null)
            {
                if (n.Polygon.Length is < 3 or > 64) throw Fail("多边形需要 3～64 个点");
                foreach (var xy in n.Polygon)
                {
                    if (xy is not [>= 0, >= 0] || xy[0] > box.Width || xy[1] > box.Height)
                        throw Fail("顶点超出热区");
                    points.Add(new(xy[0], xy[1]));
                }
                if (!Simple(points)) throw Fail("多边形重复、退化或自交");
            }
            var children = (n.Children ?? []).Select(c => Visit(c, depth + 1, canvas ? box : null)).ToArray();
            return new(id, n.Kind, n.Field, n.Action, n.Slot, Array.AsReadOnly(children), box, points.AsReadOnly(),
                n.Columns ?? 1, n.PageSize ?? 12, n.Gap ?? 12, n.Weight ?? 1, n.Fit ?? "contain", n.Alpha ?? 1, binding);
        }
    }

    private static bool Simple(List<PagePoint> p)
    {
        static int Side(PagePoint a, PagePoint b, PagePoint c) =>
            Math.Sign((b.X-a.X)*(c.Y-a.Y) - (b.Y-a.Y)*(c.X-a.X));
        for (int i = 0; i < p.Count; i++)
        {
            var a = p[i];
            var b = p[(i+1) % p.Count];
            if (Side(a, b, p[(i+2) % p.Count]) == 0) return false;
            for (int j = i+2; j < p.Count; j++)
            {
                if (i == 0 && j == p.Count-1) continue;
                var c = p[j];
                var d = p[(j+1) % p.Count];
                if (Math.Max(a.X,b.X) < Math.Min(c.X,d.X) || Math.Max(c.X,d.X) < Math.Min(a.X,b.X) ||
                    Math.Max(a.Y,b.Y) < Math.Min(c.Y,d.Y) || Math.Max(c.Y,d.Y) < Math.Min(a.Y,b.Y)) continue;
                if (Side(a,b,c)*Side(a,b,d) <= 0 && Side(c,d,a)*Side(c,d,b) <= 0) return false;
            }
        }
        return true;
    }
}
