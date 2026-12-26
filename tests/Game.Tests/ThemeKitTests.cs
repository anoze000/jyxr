using System.Text;
using System.Text.Json.Nodes;
using Game.Content.Themes;
using Game.Tools;

namespace Game.Tests;

public sealed class ThemeKitTests
{
    private static string Kit(string name) => Path.Combine(AppContext.BaseDirectory, "ThemeKit", name + ".json");

    private static ThemeCascade Load(string name) => new(new SimpleThemeImporter(ThemeScope.Game).ImportFile(Kit(name)));

    [Theory]
    [InlineData("starter")]
    [InlineData("reed-tide")]
    public void C47_ReadyForGameWithoutAssets(string name)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, ThemeCheck.Run(["check", "game", Kit(name)], output, error));
        Assert.Throws<InvalidDataException>(() => new SimpleThemeImporter(ThemeScope.Launcher).ImportFile(Kit(name)));
        Assert.Equal("#156058", Load(name).Resolve("inventory", "label", "inventory.heading").Text("textColor"));
    }

    [Fact]
    public void C47_ChangingTheDocumentReplacesEveryLayer()
    {
        var theme = Load("reed-tide");
        Assert.Equal("#AE8C50", theme.Resolve("roster", "panel").Text("borderColor"));
        Assert.Equal("#2C6259", theme.Resolve("inventory", "panel").Text("borderColor"));
        Assert.Equal(52, theme.Resolve("inventory", "label", "inventory.heading").Number("fontSize"));
        Assert.Equal("#205650", theme.Resolve("inventory", "tab", state: VisualState.Selected).Text("background"));
        Assert.Equal("#45655D", theme.Resolve("inventory", "tab", state: VisualState.Hover).Text("background"));
        var starter = Load("starter");
        Assert.Empty(starter.Resolve("inventory", "panel").Values);
        Assert.Null(starter.Resolve("inventory", "label", "inventory.heading").Number("fontSize"));
    }

    [Fact]
    public void C47_HealthWarningIsConditional()
    {
        var theme = Load("reed-tide");
        Assert.Equal("#FF784E", theme.Resolve("battle", "unit-bar", flags: new HashSet<string> { "low-health" }).Text("tint"));
        Assert.Equal("#45B99A", theme.Resolve("battle", "unit-bar").Text("tint"));
    }

    [Fact]
    public void C47_SizeErrorLocatesTheField()
    {
        var doc = JsonNode.Parse(File.ReadAllText(Kit("reed-tide")))!;
        doc["styles"]!["inventory.heading"]!["normal"]!["fontSize"] = 101;
        var error = Assert.Throws<InvalidDataException>(() => new SimpleThemeImporter(ThemeScope.Game)
            .Import(Encoding.UTF8.GetBytes(doc.ToJsonString()), "broken.json"));
        Assert.Contains("inventory.heading", error.Message);
        Assert.Contains("fontSize", error.Message);
    }

    [Fact]
    public void C48_ShotPlanIncludesBothDocumentsAndLayouts()
    {
        var plan = PreviewShot.Parse(File.ReadAllText(Kit("shots")));
        Assert.Equal(new[] { "reed-tide.json", "starter.json" },
            plan.Where(s => s.Theme != null).Select(s => s.Theme!).Distinct().Order().ToArray());
        var pages = plan.Where(s => s.Layout == "tingyue").ToArray();
        Assert.Contains(pages, s => s.Page == "inventory" && s.Sample == "empty");
        Assert.Contains(pages, s => s.Page == "inventory" && s.Sample == "full" && s.Locale == "zh-Hant");
        Assert.Contains(pages, s => s.Page == "roster" && s.Locale == "zh-Hans");
        Assert.Contains(pages, s => s.Page == "roster" && s.Locale == "zh-Hant" && s.Width == 960);
    }
}
