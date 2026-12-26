using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string DocStory = """
        # read_scroll
        flow_document('leaf:report','report_result')
        report_path = report_result
        """;
    private const string DocBlocks = """
        [{"id":"report","contexts":["game"],"title":"leaf:book","exits":["sail"],"blocks":[
          {"id":"head","kind":"quote","text":"leaf:book"},
          {"id":"note","kind":"note","label":"leaf:book","text":"leaf:price"},
          {"id":"ask","kind":"action","button":"leaf:ask"},
          {"id":"clue","kind":"paragraph","text":"leaf:book","after":"heard"},
          {"id":"balance","kind":"paragraph","text":"leaf:price"},
          {"id":"offer","kind":"paragraph","text":"leaf:caption","visible":"leaf:paid"},
          {"id":"terms","kind":"paragraph","text":"leaf:caption"},
          {"id":"go","kind":"action","button":"leaf:go"}]},
         {"id":"guide","contexts":["title"],"title":"leaf:book","blocks":[
          {"id":"rule","kind":"paragraph","text":"leaf:book"}]}]
        """;
    private const string DocButtons = """
        [{"id":"ask","contexts":["game"],"label":"leaf:book","action":[
           {"ask":"leaf:price","yes":[{"return":"heard"}],"no":[{"return":"completed"}]}]},
         {"id":"go","contexts":["game"],"label":"leaf:book","action":[{"return":"sail"}]}]
        """;

    private static ModManifest DocManifest()
    {
        var ferry = FerryManifest();
        Assert.NotNull(ferry.Capabilities);
        return ferry with { Capabilities = [.. ferry.Capabilities, new("ui.documents","1.0")] };
    }

    private static ModContentInput DocPack(string blocks = DocBlocks, string buttons = DocButtons,
        string? story = DocStory, ModManifest? manifest = null)
    {
        var pack = RichPack("""
            {"id":"book","contexts":["title","game"],"fallback":"书","parts":["渡船"]},
            {"id":"price","contexts":["game"],"fallback":"钱","parts":[{"value":"silver"},"两"]},
            {"id":"caption","contexts":["game"],"fallback":"风","parts":[
                {"if":"leaf:enough","then":["顺风"],"else":["逆风"]}]}
            """, """
            {"id":"paid","contexts":["game"],"when":"silver >= 10"},
            {"id":"enough","contexts":["game"],"when":"condition('leaf:paid')"}
            """, manifest ?? DocManifest()) with { RequiredStoryFlow = new Version(1, 0) };
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "reading-buttons.json"), buttons);
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "reading-documents.json"), blocks);
        if (story != null) WriteStory(pack.ModDirectoryPath, "report.story", story);
        return pack;
    }

    private sealed class DocHost : IRuntimeHost, IReadingDocumentHost, IReadingButtonPrompts
    {
        public GameSession Session { get; }
        public ReadingDocumentPage Page { get; private set; } = null!;
        public ReadingButtonPage Actions { get; private set; } = null!;
        public TaskCompletionSource<ButtonAnswer> Answer { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource _finish = null!;
        public int Opened { get; private set; }

        public DocHost(string buttons = DocButtons)
        {
            var pack = DocPack(buttons: buttons);
            var root = new ProjectDataRoot(AppContext.BaseDirectory);
            var main = new ModContext(root, "main", new ModManifest("main", "main", "1", ModType.Game,
                SaveImpact.Structural, Dependencies: []));
            var set = new ModLoadout(main, [new ModContext(root, pack.ModDirectoryPath, DocManifest())]);
            Session = new GameSession(new GameState(), MediaContent(pack).Repository, this,
                randomService: new NoReadingDraw(), capabilities: set.Capabilities);
        }

        public ValueTask PresentDocumentAsync(ReadingDocumentPage page, CancellationToken token)
        {
            Opened++;
            Page = page;
            Actions = page.AttachActions(this);
            _finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return new(_finish.Task.WaitAsync(token));
        }

        public void Close()
        {
            Page.Close();
            _finish.TrySetResult();
        }

        public ValueTask<ButtonOutcome> Click(string key)
        {
            Assert.True(Actions.Press(Actions.Refresh(key)));
            return Actions.ReleaseAsync(key);
        }

        // Deliberately let old answers arrive after the page or its timer is gone.
        public ValueTask<ButtonAnswer> AskAsync(IReadingText prompt, CancellationToken token) => new(Answer.Task);
        public ValueTask ShowAsync(IReadingText text, CancellationToken token) => throw new NotSupportedException();
        public ValueTask DialogueAsync(DialogueContext line, CancellationToken token) => throw new NotSupportedException();
        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken token) => throw new NotSupportedException();
        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken token) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Document72_OnlyChangedSectionsRebindAndFoldingNeverRestartsStory()
    {
        var host = new DocHost();
        var s = host.Session;
        var run = s.StoryService.ExecuteAsync("read_scroll");
        var page = host.Page;
        var first = page.Refresh().ToDictionary(row => row.Id);
        Assert.Null(first["note"].Body);
        Assert.NotNull(first["note"].Label);
        Assert.False(first["clue"].Visible);
        Assert.Null(first["offer"].Body);
        Assert.Equal("逆风", first["terms"].Body!.Render(ReadingLayout.Body).PlainText);
        Assert.Empty(page.Refresh());
        Assert.True(page.Toggle("note"));
        Assert.Equal("0两", Assert.Single(page.Refresh()).Body!.Render(ReadingLayout.Body).PlainText);
        s.State.Currency.AddSilver(10);
        var dirty = page.Refresh();
        Assert.Equal(["note", "balance", "offer", "terms"], dirty.Select(d => d.Id));
        Assert.Equal("顺风", dirty[^1].Body!.Render(ReadingLayout.Body).PlainText);
        Assert.Equal("10两", dirty[0].Body!.Render(ReadingLayout.Body).PlainText);
        Assert.True(page.Toggle("note"));
        Assert.Null(Assert.Single(page.Refresh()).Body);
        Assert.False(page.Toggle("head"));
        Assert.Equal(1, host.Opened);
        Assert.False(run.IsCompleted);
        host.Close();
        await run;
        Assert.Equal("closed", s.State.Story.Variables["report_path"].Text);
        Assert.True(s.Execution.CanSave);
    }

    [Fact]
    public async Task Document72_OneInquiryOneClueAndOnlyExitResumesDsl()
    {
        var host = new DocHost();
        var s = host.Session;
        var run = s.StoryService.ExecuteAsync("read_scroll");
        var ticket = s.Execution.Pending;
        host.Page.Refresh();
        var ask = host.Click("leaf:ask");
        Assert.False(s.Execution.CanSave);
        Assert.False(host.Page.Toggle("note"));
        Assert.False(host.Actions.Press(host.Actions.Refresh("leaf:go")));
        Assert.Same(ticket, s.Execution.Pending);
        host.Answer.SetResult(ButtonAnswer.Yes);
        Assert.Equal("heard", (await ask).Result);
        Assert.Equal("clue", Assert.Single(host.Page.Refresh()).Id);
        Assert.Equal("heard", (await host.Click("leaf:ask")).Result);
        Assert.Empty(host.Page.Refresh());
        Assert.False(s.State.Story.Variables.ContainsKey("report_result"));
        Assert.Equal("sail", (await host.Click("leaf:go")).Result);
        Assert.False(host.Page.IsCurrent);
        host.Close();
        await run;
        Assert.Equal("sail", s.State.Story.Variables["report_path"].Text);
        Assert.Equal(1, host.Opened);
        Assert.True(s.Execution.CanSave);
    }

    [Theory]
    [InlineData("close")]
    [InlineData("replace")]
    [InlineData("changed")]
    [InlineData("timeout")]
    public async Task Document72_OldConfirmationCannotPublishToNewVisit(string scenario)
    {
        var host = new DocHost(scenario == "timeout"
            ? DocButtons.Replace("\"ask\":", "\"timeoutMs\":1,\"ask\":") : DocButtons);
        var s = host.Session;
        var run = s.StoryService.ExecuteAsync("read_scroll");
        var first = host.Page;
        var old = s.Execution.Pending!;
        var ask = host.Click("leaf:ask");
        if (scenario == "replace") s.ReplaceState(new GameState());
        else if (scenario == "changed")
        {
            s.State.Currency.AddSilver(1);
            host.Answer.SetResult(ButtonAnswer.Yes);
        }
        else if (scenario == "close") host.Close();
        var result = await ask.AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        if (scenario is "timeout" or "changed")
        {
            Assert.Equal(scenario == "timeout" ? ButtonStatus.Timeout : ButtonStatus.Stale, result.Status);
            Assert.True(first.IsCurrent);
            Assert.Same(old, s.Execution.Pending);
            Assert.False(first.Refresh().Single(x => x.Id == "clue").Visible);
            host.Close();
        }
        await run;
        if (scenario == "replace") Assert.False(s.State.Story.Variables.ContainsKey("report_result"));
        var next = s.StoryService.ExecuteAsync("read_scroll");
        Assert.NotSame(first, host.Page);
        Assert.False(s.Execution.CancelRequest(old));
        host.Answer.TrySetResult(ButtonAnswer.Yes);
        Assert.Null(first.Exit);
        Assert.False(first.Toggle("note"));
        Assert.False(host.Page.Refresh().Single(x => x.Id == "clue").Visible);
        Assert.False(next.IsCompleted);
        host.Close();
        await next;
        Assert.True(s.Execution.CanSave);
    }

    [Fact]
    public async Task Document72_TitleIsIndependentAndGameNeedsStoryOwner()
    {
        var host = new DocHost();
        var s = host.Session;
        var read = ReadingDocumentPage.OpenAsync(s, "leaf:guide", ReadingContext.Title, host);
        Assert.Equal("渡船", host.Page.Refresh().Single(u => u.Id == "rule").Body!.Render(ReadingLayout.Body).PlainText);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ReadingDocumentPage.OpenAsync(s, "leaf:guide", ReadingContext.Title, host).AsTask());
        host.Close();
        Assert.Equal("closed", await read);
        Assert.Empty(s.State.Story.Variables);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ReadingDocumentPage.OpenAsync(s, "leaf:report", ReadingContext.Title, host).AsTask());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ReadingDocumentPage.OpenAsync(s, "leaf:report", ReadingContext.Game, host).AsTask());
        Assert.True(s.Execution.CanSave);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("missing")]
    [InlineData("submit")]
    [InlineData("unknown")]
    [InlineData("unreachable")]
    [InlineData("image")]
    [InlineData("context")]
    [InlineData("result")]
    [InlineData("wrong-page")]
    [InlineData("permission")]
    public void Document72_RejectsInvalidPageAndFlowAtLoad(string reason)
    {
        var blocks = reason switch
        {
            "duplicate" => DocBlocks.Replace("\"head\"", "\"note\""),
            "missing" => DocBlocks.Replace("leaf:caption", "leaf:unknown"),
            "unknown" => DocBlocks.Replace("\"quote\"", "\"html\""),
            "unreachable" => DocBlocks.Replace("\"heard\"", "\"hidden\""),
            "image" => DocBlocks.Replace("\"quote\"", "\"image\",\"image\":\"missing\""),
            "context" => DocBlocks.Replace("\"rule\",\"kind\":\"paragraph\",\"text\":\"leaf:book\"",
                "\"rule\",\"kind\":\"paragraph\",\"text\":\"leaf:price\""),
            _ => DocBlocks
        };
        var buttons = reason == "submit" ? DocButtons.Replace("{\"return\":\"sail\"}",
            "{\"submit\":\"charge\",\"on\":{\"completed\":[{\"return\":\"sail\"}]}}") : DocButtons;
        var story = reason switch
        {
            "result" => DocStory.Replace("'report_result'", "'broken name'"),
            "wrong-page" => DocStory.Replace("leaf:report", "leaf:guide"),
            _ => DocStory
        };
        var pack = DocPack(blocks, buttons, story, reason == "permission" ? FerryManifest() : null);
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(pack));
        Assert.Contains(reason is "result" or "wrong-page" ? "flow_document" : "reading-documents.json", error.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Document72_StoryMustDeclareDirectDocumentDependency(bool direct)
    {
        var book = DocPack(story: null);
        var reader = DocManifest() with { Id = "visitor", Dependencies = direct ? ["leaf"] : [] };
        var pack = MediaPack("visitor") with
        {
            RequiredStoryFlow = new Version(1, 0),
            ConditionSource = ModStateDeclaration.ReadingSource(reader)
        };
        WriteStory(pack.ModDirectoryPath, "visit.story", DocStory);
        if (direct) Assert.True(MediaContent(book, pack).Repository.ReadingDocuments.CanOpen("visitor", "leaf:report"));
        else Assert.Contains("flow_document", Assert.Throws<ContentLoadException>(() => MediaContent(book, pack)).Message);
    }
}
