using Game.Application.Mods;
using Game.Content.Loading;
using Game.Presentation.Collections;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string Layout98 = """
        [{"theme":"folio","page":"inventory","version":"1.0","root":"main","nodes":{
          "main":{"kind":"row","children":["items","detail","view","native","close"]},
          "items":{"kind":"collection","columns":3,"pageSize":6},
          "detail":{"kind":"detail"},
          "view":{"kind":"button","action":"open"},
          "native":{"kind":"button","action":"native"},
          "close":{"kind":"button","action":"back"}}}]
        """;

    private static ModContentInput Pack98(string id, string text)
    {
        var input = MediaPack(id);
        File.WriteAllText(Path.Combine(input.DataDirectoryPath, "ui-pages.json"), text);
        return input with { EnablePages = true };
    }

    [Fact]
    public void C16_WholePageReplacementIsOrderedAndReversible()
    {
        var a = Pack98("a", Layout98);
        var b = Pack98("b", Layout98.Replace("columns\":3", "columns\":1"));
        var combo = MediaContent(a, b);
        var catalog = combo.BuildMediaIndex(_ => false).Themes;
        Assert.Single(catalog.Ids);
        Assert.Equal(2, catalog.Pages.Count);
        Assert.Equal("b", catalog.Page("folio", "inventory")!.Owner);
        Assert.Equal(1, catalog.Page("folio", "inventory")!.Root.Children[0].Columns);
        Assert.Equal(["a","b"], combo.Report.History("page","folio:inventory").Select(x => x.ModId));
        Assert.Equal("a", MediaContent(b, a).Themes.Page("folio", "inventory")!.Owner);
        Assert.Equal(3, MediaContent(a).Themes.Page("folio", "inventory")!.Root.Children[0].Columns);
        Assert.Null(MediaContent().Themes.Page("folio", "inventory"));
    }

    [Fact]
    public void C16_ReorderResizeAndRemoveFollowKeysNotNamesOrSlots()
    {
        var cursor = new PageCursor();
        cursor.Bind([7, 9, 12, 14], 2);
        Assert.True(cursor.Select(1, 9, cursor.Revision));
        var revision = cursor.Revision;
        cursor.Bind([12, 7, 14, 9, 13], 3);
        Assert.Equal(9, cursor.Selected);
        Assert.Equal(1, cursor.Page);
        Assert.Equal(2, cursor.Visible);
        Assert.False(cursor.Select(0, 9, revision));
        Assert.False(cursor.Select(2, 13, cursor.Revision));
        Assert.False(cursor.Select(0, 13, cursor.Revision));
        Assert.True(cursor.Turn(-1));
        Assert.Equal(12, cursor.Selected);
        cursor.Bind([7, 9, 13], 3);
        Assert.Equal(7, cursor.Selected);
        Assert.False(cursor.Turn(1));
        cursor.Bind([9, 7], 2, true);
        Assert.Equal(9, cursor.Selected);
    }

    [Fact]
    public void C16_EmptyAndDuplicateEntriesNeverSelectPhantomItems()
    {
        var cursor = new PageCursor();
        cursor.Bind([], 1);
        Assert.Null(cursor.Selected);
        Assert.False(cursor.Turn(1));
        Assert.False(cursor.Select(0, 0, cursor.Revision));
        cursor.Bind([5], 2);
        Assert.Throws<ArgumentException>(() => cursor.Bind([5,5], 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => cursor.Bind([2], 0));
        Assert.Equal(5, cursor.Selected);
    }

    [Fact]
    public void C16_OnlyRequiredPageCapabilityCanSupplyAFile()
    {
        var add = Pack98("page", Layout98) with { EnablePages = false };
        Assert.Contains(ModCapabilities.Pages, Assert.Throws<ContentLoadException>(() => MediaContent(add)).Message);
    }

    [Theory]
    [InlineData(1600,900,true,2f,0f,-50f)]
    [InlineData(1600,900,false,1.8f,80f,0f)]
    [InlineData(400,800,true,1.6f,-440f,0f)]
    [InlineData(400,800,false,0.5f,0f,275f)]
    public void C17_OnePlaneForPaintingAndHitTesting(int w, int h, bool crop, float scale, float x, float y)
    {
        var t = new CanvasFit(w,h,800,500,crop);
        Assert.Equal(scale,t.Scale,3);
        Assert.Equal(x,t.X,3);
        Assert.Equal(y,t.Y,3);
        Assert.Equal(w/2f,t.X+400*t.Scale,3);
        Assert.Equal(h/2f,t.Y+250*t.Scale,3);
    }

    private const string Art98 = """
        [{"theme":"ink","page":"roster","version":"1.0","root":"book","nodes":{
          "book":{"kind":"column","children":["art","name","back","native"]},
          "art":{"kind":"canvas","size":[400,300],"children":["hit"]},
          "hit":{"kind":"hotspot","action":"native","rect":[-10,-5,100,80],"anchor":"bottomRight","polygon":[[0,10],[50,0],[83,60],[40,40],[10,70]]},
          "name":{"kind":"text","field":"name"},
          "native":{"kind":"button","action":"native"},
          "back":{"kind":"button","action":"back"}}}]
        """;

    [Fact]
    public void C17_AnchoredConcavePolygonHasLocalVertices()
    {
        var part = MediaContent(Pack98("ink",Art98)).Themes.Page("ink","roster")!.Root.Children[0].Children[0];
        Assert.Equal(290,part.Box.X);
        Assert.Equal(215,part.Box.Y);
        Assert.Equal(5,part.Polygon.Count);
    }

    [Theory]
    [InlineData("50,0","101,0")]
    [InlineData("-10,-5","10,-5")]
    [InlineData("bottomRight","any")]
    [InlineData("[0,10],[50,0],[83,60],[40,40],[10,70]","[0,0],[80,60],[0,60],[80,0]")]
    [InlineData("[0,10],[50,0],[83,60],[40,40],[10,70]","[0,0],[40,0],[80,0]")]
    [InlineData("\"polygon\":","\"slot\":\"missing\",\"polygon\":")]
    [InlineData("\"polygon\":","\"alpha\":32,\"polygon\":")]
    public void C17_InvalidShapeOrMaskIsLocated(string from, string to)
    {
        var input = Pack98("page",Art98.Replace(from,to));
        Assert.Contains("nodes.hit",Assert.Throws<ContentLoadException>(() => MediaContent(input)).Message);
    }

    [Theory]
    [InlineData("\"action\":\"back\"","\"action\":\"open\"")]
    [InlineData("\"action\":\"native\"","\"action\":\"back\"")]
    [InlineData("\"action\":\"open\"","\"action\":\"use\"")]
    [InlineData("\"columns\":3","\"columns\":0")]
    [InlineData("\"pageSize\":6","\"pageSize\":101")]
    [InlineData("\"pageSize\":6","\"pageSize\":6,\"pageSize\":4")]
    [InlineData("\"items\",\"detail\"","\"main\",\"detail\"")]
    [InlineData("\"items\",\"detail\"","\"detail\",\"detail\"")]
    [InlineData("\"items\",\"detail\"","\"missing\",\"detail\"")]
    [InlineData("\"items\",\"detail\"","\"items\"")]
    [InlineData("\"row\"","\"row\",\"script\":\"path\"")]
    [InlineData("\"row\"","\"row\",\"gap\":-1")]
    [InlineData("\"version\":\"1.0\"","\"version\":\"2.0\"")]
    [InlineData("\"root\":\"main\"","\"root\":\"main\",\"inset\":200")]
    public void C18_IncompleteOrUnsafeLayoutCannotReplaceAValidPage(string from, string to)
    {
        var good = Pack98("base-page", Layout98);
        var before = MediaContent(good);
        var bad = Pack98("bad", Layout98.Replace(from,to));
        Assert.Contains("ui-pages.json",Assert.Throws<ContentLoadException>(() => MediaContent(good,bad)).Message);
        Assert.Single(before.Themes.Pages);
        Assert.Equal("base-page",before.Themes.Page("folio","inventory")!.Owner);
    }

    [Fact]
    public void C18_BackOnlyInsideCroppedArtIsNotAnExit()
    {
        var input = Pack98("page",Art98.Replace("hotspot\",\"action\":\"native","hotspot\",\"action\":\"back")
            .Replace("button\",\"action\":\"back","button\",\"action\":\"native"));
        Assert.Contains("back",Assert.Throws<ContentLoadException>(()=>MediaContent(input)).Message);
    }
}
