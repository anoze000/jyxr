using Game.Content.Themes;
using Game.Tools;

namespace Game.Tests;

public sealed class F108PageTests
{
    [Theory]
    [InlineData("settlement","loot")]
    [InlineData("settlement","loss")]
    [InlineData("settlement","empty")]
    [InlineData("defeat","retry")]
    [InlineData("ending","credits")]
    [InlineData("system","menu")]
    [InlineData("settings","display")]
    [InlineData("confirm","danger")]
    [InlineData("confirm","warning")]
    [InlineData("hint","long")]
    [InlineData("toast","tones")]
    [InlineData("saves","load")]
    [InlineData("saves","save")]
    [InlineData("saves","delete")]
    public void C46_StandardPreviewOwnsAGamePage(string page, string sample)
    {
        var request = new PreviewShot(page, sample, "zh-Hant", 960, 540, Theme: "jade.json");
        Assert.Equal(request, request.Validate());
        Assert.False(request.Front);
        ThemeCascade.RequirePage(ThemeScope.Game, page);
        Assert.Throws<InvalidDataException>(() => (request with { Layout = "custom" }).Validate());
    }

    [Theory]
    [InlineData("settlement","claim")]
    [InlineData("saves","overwrite")]
    [InlineData("saves","../save-slot-1.json")]
    [InlineData("console","execute")]
    [InlineData("confirm","accept")]
    [InlineData("ending","new-game")]
    public void C46_PreviewDoesNotAcceptCommandsOrPaths(string page, string sample) =>
        Assert.Throws<InvalidDataException>(() => new PreviewShot(page, sample).Validate());

    [Fact]
    public void C44_RewardAndConfirmationStylesHaveIndependentOwners()
    {
        var skin = new SimpleThemeImporter(ThemeScope.Game).Import("""
            {"version":"1.0","kind":"simple","scope":"game","id":"ledger",
             "styles":{"settlement.detail":{"normal":{"fontSize":31}},
                       "settlement.rewards":{"normal":{"fontSize":32}},
                       "settlement.confirm":{"normal":{"fontSize":36}},
                       "confirm.accept":{"normal":{"fontSize":42}},
                       "confirm.cancel":{"normal":{"fontSize":39}}}}
            """u8.ToArray(), "ledger.json");
        var style = new ThemeCascade(skin);
        Assert.Equal(31, style.Resolve("settlement","label","settlement.detail").Number("fontSize"));
        Assert.Equal(32, style.Resolve("settlement","label","settlement.rewards").Number("fontSize"));
        Assert.Equal(36, style.Resolve("settlement","ink-button","settlement.confirm").Number("fontSize"));
        Assert.Equal(42, style.Resolve("confirm","ink-button","confirm.accept").Number("fontSize"));
        Assert.Equal(39, style.Resolve("confirm","ink-button","confirm.cancel").Number("fontSize"));
        Assert.Throws<ArgumentException>(() => style.Resolve("confirm","ink-button","settlement.confirm"));
    }
}
