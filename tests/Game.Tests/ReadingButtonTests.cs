using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Expressions;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string ButtonRows = """
        {"id":"go","contexts":["game","title"],"visible":"leaf:visible","enabled":"leaf:ready",
         "label":{"if":"leaf:new","then":"leaf:unread","else":"leaf:plain"},
         "hint":{"if":"leaf:ready","then":{"text":"leaf:plain","trigger":"hover","delayMs":800},
            "else":{"text":"leaf:locked","trigger":"both","delayMs":0,"display":"panel"}},
         "action":[{"if":"leaf:pay","then":[{"ask":"leaf:price",
             "yes":[{"if":"leaf:fast","then":[{"call":"leaf:book","on":{"paid":[{"show":"leaf:done"},{"return":"delivered"}]}}],
                      "else":[{"return":"slower"}]}],
             "no":[{"return":"declined"}]}],
           "else":[{"return":"free"}]}]},
        {"id":"book","contexts":["game","title"],"flow":[{"submit":"reserve","on":{"applied":[{"return":"paid"}]}}]},
        {"id":"other","contexts":["game"],"label":"leaf:plain","action":[{"return":"map"}]}
        """;

    private static ModContentInput ButtonPack(string rows = ButtonRows)
    {
        var manifest = ReadingManifest() with
        {
            Capabilities = [new("ui.conditions","1.0"),new("ui.rich-text","1.0"),new("ui.buttons","1.0")]
        };
        var pack = RichPack("""
            {"id":"plain","contexts":["title","game"],"fallback":"过河","parts":["过河"]},
            {"id":"unread","contexts":["title","game"],"fallback":"新","parts":["新·过河"]},
            {"id":"price","contexts":["title","game"],"fallback":"询价","parts":["付",{"value":"input_number('price')"},"两？"]},
            {"id":"locked","contexts":["title","game"],"fallback":"锁","parts":["等待船家"]},
            {"id":"done","contexts":["title","game"],"fallback":"成","parts":["已登记"]}
            """, """
            {"id":"visible","contexts":["title","game"],"when":"input_bool('visible')"},
            {"id":"ready","contexts":["title","game"],"when":"input_bool('ready')"},
            {"id":"new","contexts":["title","game"],"when":"input_bool('new')"},
            {"id":"pay","contexts":["title","game"],"when":"input_bool('pay')"},
            {"id":"fast","contexts":["title","game"],"when":"input_bool('fast')"}
            """, manifest);
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "reading-buttons.json"), "[" + rows + "]");
        return pack;
    }

    private sealed class FerryPage : IReadingButtonPrompts, IDisposable
    {
        public readonly GameSession Session;
        public readonly ReadingButtonPage Page;
        public ButtonOffer Offer = new("pier-1", 4, 3, "1 seat");
        public bool Visible = true, Ready = true, Pay = true, Fast = true, New;
        public int Wallet = 10, Commits;
        public TaskCompletionSource<ButtonAnswer> Answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly List<string> Log = [];
        public string Receipt = "applied";
        public bool Leave;
        public FerryPage(string rows = ButtonRows)
        {
            Session = ReadSession(ButtonPack(rows));
            Page = new(Session, ReadingContext.Game, ["leaf:go","leaf:other"], Read, this,
                [new("leaf:go", "leaf:reserve", ReadingContext.Game, Commit)]);
        }

        public ButtonInputs Read(string key) => new(Offer, new Dictionary<string, ExpressionValue>
        {
            ["visible"] = ExpressionValue.FromBoolean(Visible), ["ready"] = ExpressionValue.FromBoolean(Ready),
            ["new"] = ExpressionValue.FromBoolean(New), ["pay"] = ExpressionValue.FromBoolean(Pay),
            ["fast"] = ExpressionValue.FromBoolean(Fast), ["price"] = ExpressionValue.FromNumber(Offer.Price)
        });

        private ButtonReceipt Commit(ButtonOffer offer)
        {
            Assert.Equal(Offer, offer);
            if (Receipt == "throw") throw new InvalidOperationException("拒绝支付");
            Commits++;
            if (Receipt == "applied") Wallet -= (int)offer.Price;
            return new(Receipt, Leave, Accepted: Receipt == "applied");
        }

        public ValueTask<ButtonAnswer> AskAsync(IReadingText text, CancellationToken token)
        {
            Log.Add(text.Render(ReadingLayout.Hint).PlainText);
            // Deliberately late, uncooperative host. The page must abandon the wait itself.
            return new(Answer.Task);
        }
        public ValueTask ShowAsync(IReadingText text, CancellationToken token)
        {
            Log.Add(text.Render(ReadingLayout.Body).PlainText);
            return ValueTask.CompletedTask;
        }
        public ReadingButtonState State => Page.Refresh("leaf:go");
        public ValueTask<ButtonOutcome> Click()
        {
            Assert.True(Page.Press(State));
            return Page.ReleaseAsync("leaf:go");
        }
        public void Dispose() => Page.Dispose();
    }

    [Fact]
    public async Task Buttons64_HiddenLockedIndependentLabelsHintsAndSameNameActions()
    {
        using var f = new FerryPage { Visible = false };
        Assert.False(f.State.Visible);
        Assert.Null(f.State.Help);
        Assert.False(f.Page.Press(f.State));
        f.Visible = true;
        f.Ready = false;
        var locked = f.State;
        Assert.True(locked.Visible);
        Assert.False(f.Page.Press(locked));
        Assert.Equal("等待船家", locked.Help!.Render(ReadingLayout.Hint).PlainText);
        Assert.Equal(new ButtonHint("leaf:locked", ButtonHintTrigger.Both, 0, true), locked.Hint);
        f.Ready = true;
        f.Pay = false;
        var other = f.Page.Refresh("leaf:other");
        Assert.Equal(other.Label!.Render(ReadingLayout.Label).PlainText, f.State.Label!.Render(ReadingLayout.Label).PlainText);
        Assert.True(f.Page.Press(other));
        Assert.Equal("map", (await f.Page.ReleaseAsync("leaf:other")).Result);
        Assert.Equal("free", (await f.Click()).Result);
        f.New = true;
        Assert.Equal("新·过河", f.State.Label!.Render(ReadingLayout.Label).PlainText);
        Assert.Equal(800, f.State.Hint!.DelayMs);
        Assert.Equal("free", (await f.Click()).Result);
        Assert.Empty(f.Log);
        Assert.Equal(10, f.Wallet);
    }

    [Theory]
    [InlineData("price")]
    [InlineData("target")]
    [InlineData("revision")]
    [InlineData("parameters")]
    [InlineData("pay")]
    [InlineData("visible")]
    [InlineData("ready")]
    public async Task Buttons64_MouseUpCannotSwitchTheOperation(string field)
    {
        using var f = new FerryPage();
        Assert.True(f.Page.Press(f.State));
        switch (field)
        {
            case "price": f.Offer = f.Offer with { Price = 7 }; break;
            case "target": f.Offer = f.Offer with { Target = "pier-2" }; break;
            case "revision": f.Offer = f.Offer with { Revision = 5 }; break;
            case "parameters": f.Offer = f.Offer with { Parameters = "2 seats" }; break;
            case "pay": f.Pay = false; break;
            case "visible": f.Visible = false; break;
            case "ready": f.Ready = false; break;
        }
        Assert.Equal(ButtonStatus.Stale, (await f.Page.ReleaseAsync("leaf:go")).Status);
        Assert.Equal(10, f.Wallet);
        Assert.Empty(f.Log);
        Assert.Null(f.Session.Execution.Pending);
    }

    [Theory]
    [InlineData(ButtonAnswer.Yes, ButtonStatus.Completed, "delivered", 7)]
    [InlineData(ButtonAnswer.No, ButtonStatus.Completed, "declined", 10)]
    [InlineData(ButtonAnswer.Cancel, ButtonStatus.Cancelled, null, 10)]
    public async Task Buttons64_ThreeAnswersOneDeliveryAndReceipt(ButtonAnswer answer, ButtonStatus status, string? result, int wallet)
    {
        using var f = new FerryPage();
        var old = f.State;
        Assert.True(f.Page.Press(old));
        var pending = f.Page.ReleaseAsync("leaf:go");
        Assert.True(f.Page.Busy);
        Assert.False(f.Session.Execution.CanSave);
        Assert.False(f.Page.Press(f.State));
        Assert.Equal(ButtonStatus.Busy, (await f.Page.ReleaseAsync("leaf:go")).Status);
        Assert.Equal(10, f.Wallet);
        Assert.Equal("付3两？", Assert.Single(f.Log));
        var ticket = f.Session.Execution.Pending!;
        Assert.Equal("pier-1", ticket.Target);
        f.Answer.SetResult(answer);
        var response = await pending;
        Assert.Equal(status, response.Status);
        Assert.Equal(result, response.Result);
        Assert.Equal(wallet, f.Wallet);
        Assert.Equal(wallet == 7 ? 1 : 0, f.Commits);
        Assert.Equal(wallet == 7 ? 2 : 1, f.Log.Count);
        Assert.False(f.Page.Press(old));
        Assert.False(f.Session.Execution.CancelRequest(ticket));
        Assert.True(f.Session.Execution.CanSave);
        Assert.False(f.Page.Busy);
    }

    [Theory]
    [InlineData("price")]
    [InlineData("fast")]
    [InlineData("pay")]
    [InlineData("replace")]
    [InlineData("retire")]
    [InlineData("close")]
    [InlineData("profile")]
    public async Task Buttons64_ChangedConfirmationCannotChargeOrFollowANewBranch(string change)
    {
        using var f = new FerryPage();
        var task = f.Click();
        switch (change)
        {
            case "price": f.Offer = f.Offer with { Price = 9 }; break;
            case "fast": f.Fast = false; break;
            case "pay": f.Pay = false; break;
            case "replace": f.Session.ReplaceState(new GameState()); break;
            case "retire": f.Session.Retire(); break;
            case "close": f.Page.Dispose(); break;
            case "profile": f.Session.ReplaceProfile(new GameProfile()); break;
        }
        f.Answer.SetResult(ButtonAnswer.Yes);
        Assert.Equal(ButtonStatus.Stale, (await task).Status);
        Assert.Null(f.Session.Execution.Pending);
        Assert.Equal(0, f.Commits);
    }

    [Fact]
    public async Task Buttons64_TimeoutLateReplyNewRequestAndBusinessRejection()
    {
        using var f = new FerryPage();
        var old = f.Answer;
        var first = f.Click();
        var ticket = f.Session.Execution.Pending!;
        Assert.True(f.Session.Execution.CancelRequest(ticket, timedOut: true));
        Assert.Equal(ButtonStatus.Timeout, (await first).Status);
        f.Answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var retry = f.Click();
        old.SetResult(ButtonAnswer.Yes);
        Assert.False(f.Session.Execution.CancelRequest(ticket));
        Assert.True(f.Page.Busy);
        f.Receipt = "denied";
        f.Answer.SetResult(ButtonAnswer.Yes);
        var rejected = await retry;
        Assert.Equal(ButtonStatus.Failed, rejected.Status);
        Assert.Equal("denied", rejected.Result);
        Assert.Equal(10, f.Wallet);
        Assert.DoesNotContain("已登记", f.Log);
    }

    [Fact]
    public async Task Buttons64_ErrorAndNavigationStopOldFlow()
    {
        using var f = new FerryPage { Receipt = "throw" };
        f.Answer.SetResult(ButtonAnswer.Yes);
        Assert.Equal(ButtonStatus.Failed, (await f.Click()).Status);
        Assert.False(f.Page.Busy);
        Assert.Equal(10, f.Wallet);
        f.Receipt = "applied";
        f.Leave = true;
        Assert.Equal(ButtonStatus.Left, (await f.Click()).Status);
        Assert.Equal(7, f.Wallet);
        Assert.DoesNotContain("已登记", f.Log);
        Assert.False(f.State.Visible);
    }

    [Fact]
    public void Buttons64_ChecksPermissionOnAllPathsAndRejectsForeignPages()
    {
        using var f = new FerryPage();
        using var g = new FerryPage();
        Assert.False(g.Page.Press(f.State));
        Assert.Throws<InvalidOperationException>(() => new ReadingButtonPage(f.Session, ReadingContext.Title,
            ["leaf:go"], f.Read, f, [new("leaf:go","leaf:reserve",ReadingContext.Game, _ => new("bad"))]));
        Assert.Throws<InvalidOperationException>(() => new ReadingButtonPage(f.Session, ReadingContext.History,
            ["leaf:go"], f.Read, f));
    }

    [Theory]
    [InlineData("""{"if":"leaf:pay","then":[{"return":"ok"}]}""")]
    [InlineData("""{"if":"leaf:pay","then":[{"return":"ok"}],"else":[{"call":"leaf:gone"}]}""")]
    [InlineData("""{"show":"other:locked"}""")]
    [InlineData("""{"ask":"leaf:price","yes":[{"return":"ok"}],"no":[]}""")]
    [InlineData("""{"submit":"other:cmd"}""")]
    [InlineData("""{"eval":"anything"}""")]
    [InlineData("""{"return":"ok","show":"leaf:plain"}""")]
    public void Buttons64_InvalidActionsIncludePackItemAndField(string step)
    {
        var pack = ButtonPack($$$"""
            {"id":"broken","contexts":["game"],"label":"leaf:plain","action":[{{{step}}}]}
            """);
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(pack));
        Assert.Contains("leaf/data/reading-buttons.json[0]", error.Message);
        Assert.Contains("leaf:broken", error.Message);
        Assert.Contains("action", error.Message);
    }

    [Fact]
    public async Task Buttons64_FirstRouteCannotChangeBeforePressOrWhileHovering()
    {
        using var f = new FerryPage();
        var old = f.State;
        f.Pay = false;
        Assert.False(f.Page.Press(old));
        var free = f.State;
        Assert.True(f.Page.Press(free));
        f.Pay = true;
        _ = f.State;
        f.Pay = false;
        Assert.Equal(ButtonStatus.Disabled, (await f.Page.ReleaseAsync(free.Key)).Status);
        Assert.Empty(f.Log);
        Assert.Equal(0, f.Commits);
    }

    [Fact]
    public async Task Buttons64_NativeTimerAbandonsAnUncooperativeHost()
    {
        using var f = new FerryPage(ButtonRows.Replace("\"ask\":", "\"timeoutMs\":1,\"ask\":"));
        var expired = await f.Click().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ButtonStatus.Timeout, expired.Status);
        Assert.False(f.Page.Busy);
        f.Answer.SetResult(ButtonAnswer.Yes);
        Assert.Equal(10, f.Wallet);
        Assert.Null(f.Session.Execution.Pending);
    }

    [Fact]
    public async Task Buttons64_MissingRequiredPromptValueCannotAuthorizePayment()
    {
        using var f = new FerryPage();
        ButtonInputs Missing(string key)
        {
            var data = f.Read(key);
            var values = data.Values!.ToDictionary();
            values.Remove("price");
            return data with { Values = values };
        }
        using var page = new ReadingButtonPage(f.Session, ReadingContext.Title, ["leaf:go"], Missing, f,
            [new("leaf:go", "leaf:reserve", ReadingContext.Title, _ => throw new InvalidOperationException("unexpected"))]);
        Assert.True(page.Press(page.Refresh("leaf:go")));
        f.Answer.SetResult(ButtonAnswer.Yes);
        var error = await page.ReleaseAsync("leaf:go");
        Assert.Equal(ButtonStatus.Failed, error.Status);
        Assert.Contains("price", error.Diagnostic);
        Assert.Empty(f.Log);
    }

    [Fact]
    public void Buttons64_CyclesAndOptionalCapabilityAreRejected()
    {
        var cyclic = ButtonPack("""
            {"id":"f","contexts":["title"],"flow":[{"call":"leaf:g"}]},
            {"id":"g","contexts":["title"],"flow":[{"call":"leaf:f"}]}
            """);
        Assert.Contains("循环", Assert.Throws<ContentLoadException>(() => MediaContent(cyclic)).Message);
        var pack = ButtonPack();
        Assert.Contains("ui.buttons", Assert.Throws<ContentLoadException>(() =>
            MediaContent(pack with { ConditionSource = pack.ConditionSource! with { Buttons = false } })).Message);
    }
}
