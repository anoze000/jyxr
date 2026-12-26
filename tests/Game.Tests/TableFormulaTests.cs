using Game.Content.Loading;
using Game.Core.Definitions;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    [Fact]
    public async Task FormulaOrderSnapshotsAndIntermediateValuesAreRepeatable()
    {
        var session = TableSession("""
            [{"id":"early","columns":{"rate":{"type":"number","default":1}},"rows":[{"id":"tier","from":2,"values":{"rate":3}}],
              "formula":{"start":"original","steps":[{"id":"cap","op":"min","value":3000},{"id":"scale","op":"mul","input":"column:rate"}]}},
             {"id":"late","formula":{"start":"original","steps":[{"id":"scale","op":"mul","value":3},{"id":"cap","op":"min","value":3000}]}},
             {"id":"net","formula":{"start":"current","steps":[{"id":"net","op":"sub","input":"actual"},{"id":"integer","op":"round"}]}}]
            """, """
            # show_quote
            price = table_formula('early',2,3100,50,100)
            middle = table_formula('early',2,3100,50,100,'cap')
            other = table_formula('late',2,3100,50,100)
            net = table_formula('net',1,10,3.5,6)
            """, new());
        for (int i = 0; i < 2; i++)
        {
            await session.StoryService.ExecuteAsync("show_quote");
            var v = session.State.Story.Variables;
            Assert.Equal(9000, v["price"].Number);
            Assert.Equal(3000, v["middle"].Number);
            Assert.Equal(3000, v["other"].Number);
            Assert.Equal(-3, v["net"].Number);
        }
        var table = session.ContentRepository.Tables.Get("early");
        Assert.Equal([3100d, 3000d, 9000d], table.Calculate(2, new(3100, 1, 1)).Trace.Select(p => p.Value));
        Assert.Equal(3000, table.Calculate(1, new(3100, 1, 1)).Value);
    }

    [Fact]
    public async Task MissingValueDivisionAndOverflowFailClosed()
    {
        var session = TableSession("""
            [{"id":"fee","columns":{"k":{"type":"number","nullable":true,"default":null}},
              "rows":[{"id":"free","from":2,"values":{"k":0}},{"id":"valid","from":3,"priority":1,"values":{"k":0.1}}],
              "formula":{"start":"actual","steps":[{"id":"per","op":"div","input":"column:k"}]}}]
            """, """
            # grant
            if table_calculable('fee',1,0,0,10) or table_calculable('fee',2,0,0,10)
              change_silver(2)
            """, new());
        await session.StoryService.ExecuteAsync("grant");
        Assert.Equal(0, session.State.Currency.Silver);
        var table = session.ContentRepository.Tables.Get("fee");
        foreach (var level in new[] { 1, 2, 3 })
            Assert.Throws<InvalidOperationException>(() => table.Calculate(level, new(0, 0, double.MaxValue)));
        Assert.Equal(100, table.Calculate(3, new(0, 0, 10)).Value);
    }

    [Fact]
    public void UnboundFormulaColumnReportsSourceBeforeStarting()
    {
        var error = Assert.Throws<ContentLoadException>(() => TableSession("""
            [{"id":"bad","formula":{"start":"column:no","steps":[{"id":"x","op":"ceil"}]}}]
            """, "# unused\nchange_silver(1)", new()));
        Assert.Contains("column:no", error.Message);
        Assert.Contains("courtyard", error.Message);
    }
}
