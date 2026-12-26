using System.Text.Encodings.Web;
using System.Text.Json;
using Game.Content.Themes;

namespace Game.Tools;

public static class ThemeCheck
{
    public static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        var catalog = ThemeCatalog.Document;
        if (args is ["catalog"])
        {
            output.WriteLine(catalog.GetRawText());
            return 0;
        }
        if (args.Length != 3 || args[0] is not ("show" or "check") || args[1] is not ("game" or "launcher"))
        {
            error.WriteLine("ThemeCheck catalog | show game|launcher 目标ID | check game|launcher 文件.json");
            return 2;
        }

        var scope = args[1] == "game" ? ThemeScope.Game : ThemeScope.Launcher;
        if (args[0] == "show")
        {
            if (!ThemeCatalog.TryTarget(args[2], scope, out var target))
            {
                error.WriteLine($"{args[1]} 未公开目标：{args[2]}");
                return 1;
            }
            var states = ThemeCatalog.States(target);
            var parameters = states.EnumerateObject().SelectMany(p => p.Value.EnumerateArray())
                .Select(p => p.GetString()!).Distinct().ToDictionary(key => key, key => catalog.GetProperty("parameters").GetProperty(key));
            var resources = catalog.GetProperty("resources").EnumerateObject()
                .Where(p => parameters.Values.Any(v => v.GetProperty("type").ValueEquals(p.Value.GetProperty("type").GetString())) &&
                    ThemeCatalog.TryResource(p.Name, scope, p.Value.GetProperty("type").GetString()!, out _))
                .ToDictionary(p => p.Name, p => p.Value.GetProperty("type").GetString());
            output.WriteLine(JsonSerializer.Serialize(new
            {
                version = ThemeCatalog.Version, scope = args[1], id = args[2], target, states, parameters, resources,
                cascade = ThemeCatalog.Cascade,
                fallback = catalog.GetProperty("fallback")
            }, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            return 0;
        }
        try
        {
            var theme = new SimpleThemeImporter(scope).ImportFile(args[2]);
            static int Count(JsonElement rows) => rows.EnumerateObject()
                .Sum(target => target.Value.EnumerateObject().Sum(state => state.Value.EnumerateObject().Count()));
            int count = Count(theme.Document.GetProperty("styles"));
            if (theme.Document.TryGetProperty("conditions", out var conditions))
                count += conditions.EnumerateObject().Sum(flag => Count(flag.Value));
            if (theme.Document.TryGetProperty("feedback", out var feedback)) count += Count(feedback);
            output.WriteLine($"simple {theme.Document.GetProperty("version").GetString()} {args[1]} {theme.Id}：{count} 项参数。");
            return 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }
}
