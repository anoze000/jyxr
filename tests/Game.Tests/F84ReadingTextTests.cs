using Game.Core.Definitions;
using Game.Core.Model;
using Game.Expressions;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    [Theory]
    [InlineData("zh-Hans", "付银 2 两", "耗时 1 时辰", "若失败：获得 1 两", "获得 8 两", "实际：")]
    [InlineData("zh-Hant", "付銀 2 兩", "耗時 1 時辰", "若失敗：獲得 1 兩", "獲得 8 兩", "實際：")]
    public async Task F84_ChoiceKeepsDisclosureAndOneActualReceipt(string locale, string fee, string duration,
        string warning, string gain, string receipt)
    {
        var host = new TeaHost();
        var draws = new TeaDraw(64);
        var session = TeaSession(host, TeaCheck, AllFacts, story: TeaDynamic, draws: draws, history: true);
        session.SetDisplayLanguage(locale);
        session.Settings.CheckDetail = CheckDisclosure.Name;
        var run = session.StoryService.ExecuteAsync("tea_visit");
        Assert.Contains(fee, host.Hint);
        Assert.Contains(duration, host.Hint);
        Assert.Contains(warning, host.Hint);
        Assert.DoesNotContain("65%", host.Hint);
        Assert.Equal(0, draws.Count);
        host.Menu.Choice.SetResult(0);
        await run;
        Assert.Equal(1, draws.Count);
        Assert.Equal(16, session.State.Currency.Silver);
        Assert.Equal(receipt + fee + "，" + duration + "，" + gain, Assert.Single(host.Receipts));
        session.SetDisplayLanguage(locale == "zh-Hant" ? "zh-Hans" : "zh-Hant");
        var row = Assert.Single(session.History.Snapshot());
        Assert.Contains(warning, row.Quote);
        Assert.Equal(fee + "，" + gain + "，" + duration, row.Receipt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{"note":"只说此句 {@0}"}""")]
    public async Task F84_HiddenFactsStayHiddenEvenWithoutTranslation(string? show)
    {
        var host = new TeaHost();
        var session = TeaSession(host, TeaOrder, show, history: true);
        session.SetDisplayLanguage("zh-Hant-TW");
        var run = session.StoryService.ExecuteAsync("tea_visit");
        Assert.Equal(show == null ? "" : "只说此句 {@0}", host.Hint);
        host.Menu.Choice.SetResult(0);
        await run;
        Assert.Empty(host.Receipts);
        var row = Assert.Single(session.History.Snapshot());
        Assert.Equal(show == null ? null : "只说此句 {@0}", row.Quote);
        Assert.Null(row.Receipt);
        Assert.Equal(7, session.State.Currency.Silver);
    }

    [Fact]
    public async Task F84_ArrivalDeliveryAndConditionalWarningsKeepSameClockAndIdentity()
    {
        var host = new TeaHost();
        var session = CourierSession(host, DueRule.Replace("\"id\":", "\"deliverySlots\":1,\"id\":"),
            """{"time":true,"delivery":"leaf:letter","reminders":"leaf:open","placement":"both"}""");
        await session.StoryService.ExecuteAsync("timed");
        session.SetDisplayLanguage("zh-Hant");
        var tw = Assert.Single(session.Reminders.Journal());
        var cn = Assert.Single(session.Reminders.Journal("zh-Hans"));
        Assert.Equal(cn.Identity, tw.Identity);
        Assert.Contains("次日子时", cn.Detail);
        Assert.Contains("次日子時", tw.Detail);
        Assert.Contains("另需 1 時辰交付", tw.Detail);
        var run = session.StoryService.ExecuteAsync("tea_visit");
        Assert.Contains("抵達 次日子時", host.Hint);
        Assert.Contains("交付 次日丑時", host.Hint);
        Assert.Contains("可按時抵達，交付將逾期", host.Hint);
        Assert.Contains(host.Row.Help!.Render(ReadingLayout.Hint).Runs, r => r.Style == ReadingStyle.Warning);
        session.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(false));
        Assert.Equal("耗時 1 時辰", host.Hint);
        host.Menu.Choice.SetResult(1);
        await run;
        Assert.Equal(TimeSlot.Hai, session.State.Clock.TimeSlot);
        Assert.Equal("waiting", session.State.Story.FindTask("letter")!.Status);
    }

    [Fact]
    public async Task F84_DocumentLocaleDoesNotRevealClosedNotesOrNewBranches()
    {
        var host = new DocHost();
        var session = host.Session;
        var run = session.StoryService.ExecuteAsync("read_scroll");
        foreach (var locale in new[] { "zh-Hans", "zh-Hant" })
        {
            session.SetDisplayLanguage(locale);
            var rows = host.Page.Refresh(force: true, locale: locale).ToDictionary(row => row.Id);
            Assert.Null(rows["note"].Body);
            foreach (var id in new[] { "offer", "clue" })
            {
                if (locale == "zh-Hans")
                {
                    Assert.False(rows[id].Visible);
                    Assert.Null(rows[id].Body);
                }
                else Assert.DoesNotContain(id, rows.Keys); // Still hidden: no update, even on a forced redraw.
            }
            Assert.Equal("逆风", rows["terms"].Body!.Render(ReadingLayout.Body, locale).PlainText);
            Assert.Empty(host.Page.Refresh(locale: locale));
        }
        Assert.Equal(1, host.Opened);
        host.Close();
        await run;
        Assert.Equal("closed", session.State.Story.Variables["report_path"].Text);
    }

    [Fact]
    public async Task F84_LocalizedNarrationDoesNotRepickAnEncounter()
    {
        const string view = """
            {"id":"view","contexts":["game"],"fallback":"渡口",
             "parts":[{"if":"leaf:wet","then":["江边有雨"],"else":["天晴"]}],
             "locales":{"zh-Hant":[{"if":"leaf:wet","then":["江邊有雨"],"else":["天晴"]}]}}
            """;
        var rng = new RumorRandom(0);
        var session = RumorSession(rng, text: view);
        await session.StoryService.ExecuteAsync("draw", Visit("F84"));
        session.State.Story.SetVariable("rain", ExpressionValue.FromBoolean(true));
        var line = session.Conditions.Capture(ReadingContext.Game).BindText("leaf:view");
        Assert.Equal("江边有雨", line.Render(ReadingLayout.Body, "zh-Hans").PlainText);
        Assert.Equal("江邊有雨", line.Render(ReadingLayout.Body, "zh-Hant").PlainText);
        Assert.Equal("fish", Message(session));
        Assert.Single(rng.Bounds);
    }
}
