using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;
using Game.Presentation.Reading;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ModContentInput Language85(string id = "test-base", bool native = false, bool translation = false)
    {
        bool primary = id == "test-base";
        var directory = primary ? CreateTestPrimaryModDirectory() : translation
            ? Path.Combine(CreateTempProjectDataRoot().ModsDirectoryPath, id) : CreateSparseAddonDirectory();
        var folder = Path.Combine(directory, "language");
        List<string> files = [];
        void Add(string tag, string body)
        {
            Directory.CreateDirectory(Path.Combine(folder, tag));
            files.Add(tag + "/menu.yml");
            File.WriteAllText(Path.Combine(folder, tag, "menu.yml"), body);
        }
        if (!translation) Add("zh-Hans", "prompt: \"去哪儿\"\nroad: \"走山路\"\n");
        if (native || translation) Add("zh-Hant", "prompt: \"去哪兒\"\n");
        File.WriteAllText(Path.Combine(folder, "manifest.json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            format = 1, target = translation ? "test-base" : id, version = "1", defaultLanguage = "zh-Hans", files
        }));
        return new(id, directory, primary)
        {
            EnableLanguages = !translation, ModVersion = "1",
            TranslationDependency = translation ? ("test-base", "1") : null
        };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void F85_B22_OnlyPrimarySupportFollowsAndPartialTranslationKeepsTarget(bool native)
    {
        var primary = Language85(native: native);
        var addon = Language85("flower", native: true);
        var translation = Language85("gloss", translation: true);
        var source = LanguagePackLoader.Read(primary.ModId, primary.ModDirectoryPath);
        string digest = source.Exact("zh-Hans", "prompt")!.SourceSha256;
        string pin = Path.Combine(translation.ModDirectoryPath, "language", "sources.json");
        void SavePin(string hash) => File.WriteAllText(pin, System.Text.Json.JsonSerializer.Serialize(new { prompt = hash }));
        SavePin(digest);
        ModContentInput[] enabled = native ? [primary, addon] : [primary, addon, translation];
        var pref = LauncherLanguages.Empty.Apply("zh-Hant", null, null)!;
        var loader = new JsonContentLoader();
        var repo = loader.LoadModContent(enabled).Repository;
        var route = repo.PrimaryLanguages!;
        string target = route.Resolve(pref.ForGame(primary.ModId))!;
        Assert.Equal("zh-Hant", target);
        Assert.Equal("zh-Hant-TW", route.Resolve("zh-Hant-TW"));
        Assert.Equal(target, LanguageAvailability.Inspect(enabled).Primary.Resolve("zh-Hant"));
        Assert.Equal("去哪兒", repo.Languages!.Resolve("test-base", "prompt", target).Value);
        Assert.Equal("走山路", repo.Languages.Resolve("test-base", "road", target).Value);
        Assert.Equal("zh-Hant", ClientText.ForSystem(target).Language);
        Assert.Equal("zh-Hans", route.Resolve("en"));
        var own = pref.Apply(pref.Global, primary.ModId, "zh-Hans")!;
        Assert.Equal("zh-Hans", route.Resolve(own.ForGame(primary.ModId)));
        var follow = own.Apply(own.Global, primary.ModId, null)!;
        Assert.Empty(follow.Games);
        Assert.Equal(target, route.Resolve(follow.ForGame(primary.ModId)));
        Assert.Null(LanguageAvailability.Inspect([TableBase]).Primary.Resolve(null));
        Assert.Equal("zh-Hans", LanguageAvailability.Inspect([TableBase]).Primary.Resolve("zh-Hant"));
        if (native) return;
        var disabled = loader.LoadModContent([primary, addon]).Repository.PrimaryLanguages!;
        Assert.Equal("zh-Hans", disabled.Resolve(follow.Global));
        SavePin(new string('0', 64));
        Assert.Equal("zh-Hans", loader.LoadModContent(enabled).Repository.PrimaryLanguages!.Resolve(follow.Global));
        SavePin("bad");
        Assert.Throws<ContentLoadException>(() => loader.LoadModContent(enabled));
        Assert.Equal("去哪兒", repo.Languages.Resolve(primary.ModId, "prompt", target).Value);
        SavePin(digest);
        Assert.Equal("zh-Hant", loader.LoadModContent(enabled).Repository.PrimaryLanguages!.Resolve(follow.Global));
        Assert.Equal("zh-Hant", pref.Global);
        Assert.Empty(pref.Games);
    }

    [Fact]
    public void F85_B22_SettingsKeepOrderAndRejectUnreadableFile()
    {
        var path = CreateTempProjectDataRoot().LauncherSettingsPath;
        var store = new LauncherSettingsStore(path);
        store.Save(LauncherSettingsRecord.Empty with
        {
            PrimaryModId = "river", EnabledAddonIds = ["a", "b"],
            Languages = LauncherLanguages.Empty.Apply("zh-Hant", "lake", "zh-Hans")
        });
        var saved = store.LoadForUpdate();
        store.Save(saved with { Languages = saved.Languages!.Apply(saved.Languages.Global, "river", "zh-Hans") });
        var next = store.LoadForUpdate();
        Assert.Equal(["a", "b"], next.GetOrders()["river"]);
        Assert.Equal("zh-Hant", next.Languages!.Global);
        Assert.Equal(2, next.Languages.Games.Count);
        File.WriteAllText(path, "{");
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => store.LoadForUpdate());
        Assert.Equal("{", File.ReadAllText(path));
    }

    [Fact]
    public async Task F85_B22_ExpandedDocumentKeepsVisitAndStaleGesturesCannotConfirm()
    {
        var host = new DocHost();
        var s = host.Session;
        s.SetDisplayLanguage("zh-Hans");
        var run = s.StoryService.ExecuteAsync("read_scroll");
        var page = host.Page;
        var ticket = s.Execution.Pending;
        page.Refresh();
        Assert.True(page.Toggle("note"));
        s.SetDisplayLanguage("zh-Hant");
        var rows = page.Refresh(force: true, locale: s.Display.Locale).ToDictionary(r => r.Id);
        Assert.NotNull(rows["note"].Body);
        Assert.DoesNotContain("clue", rows.Keys); // Unchanged hidden blocks are never rebound.
        Assert.Same(ticket, s.Execution.Pending);
        Assert.Equal(1, host.Opened);
        Assert.False(run.IsCompleted);
        host.Close();
        await run;

        using var f = new FerryPage();
        f.Session.SetDisplayLanguage("zh-Hans");
        Assert.True(f.Page.Press(f.State));
        f.Session.SetDisplayLanguage("zh-Hant");
        Assert.Equal(ButtonStatus.Stale, (await f.Page.ReleaseAsync("leaf:go")).Status);
        var confirm = f.Click();
        f.Session.SetDisplayLanguage("zh-Hans");
        f.Session.SetDisplayLanguage("zh-Hant");
        f.Answer.SetResult(ButtonAnswer.Yes);
        Assert.Equal(ButtonStatus.Stale, (await confirm).Status);
        Assert.Equal((10, 0), (f.Wallet, f.Commits));
    }

    private sealed class Deadline85 : TimeProvider
    {
        public long Now;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Now;
        public TaskCompletionSource<TimeSpan> Redraw { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (Now != 0) Redraw.TrySetResult(dueTime);
            return base.CreateTimer(callback, state, dueTime, period);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task F85_B23_OnlyRepaintBoundLabelsKeepTicketDeadlineAndIgnoreLateChoice(bool timed)
    {
        var input = Language85(native: true) with
        {
            EnableStoryFlow = true,
            ConditionSource = new ReadingConditionSource(false, [], new Dictionary<string, ReadingStateField>())
                { Languages = true, StoryLanguages = true }
        };
        WriteStory(input.ModDirectoryPath, "test.story", timed ? """
            # test_story
            change_silver(8)
            flow_choose('answer','@loc(prompt)',['a','b'],['@loc(prompt)','@loc(road)'],10000)
            """ : """
            # test_story
            change_silver(8)
            客：@loc(prompt)
            - @loc(prompt)
              answer_key = 'a'
            - @loc(road)
              answer_key = 'b'
            """);
        var repo = new JsonContentLoader().LoadFromMods([input]);
        var clock = new Deadline85();
        var host = new FlowHost();
        var s = new GameSession(new GameState(), repo, host, timeProvider: clock,
            capabilities: ConfigCapabilities("story.flow"));
        s.SetDisplayLanguage("zh-Hans");
        var generation = s.Generation;
        var run = s.StoryService.ExecuteAsync("test_story");
        var ticket = Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        Assert.Equal("去哪儿", host.Current!.PromptText);
        var old = host.Choice;
        host.Choice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        clock.Now = 3200;
        s.SetDisplayLanguage("zh-Hant");
        await host.SecondMenu.Task.WaitAsync(TimeSpan.FromSeconds(3));
        if (timed) Assert.Equal(TimeSpan.FromMilliseconds(6800), await clock.Redraw.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal("去哪兒", host.Current.PromptText);
        Assert.Equal("去哪兒", host.Current.Options[0].Text);
        Assert.Equal("走山路", host.Current.Options[1].Text);
        Assert.Same(ticket, s.Execution.Pending);
        Assert.Equal(generation, s.Generation);
        old.SetResult(0);
        host.Choice.SetResult(1);
        await run.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("b", s.State.Story.Variables["answer_key"].Text);
        Assert.Equal(8, s.State.Currency.Silver);
        Assert.Equal(2, host.Calls);
    }

    [Fact]
    public async Task F85_B23_ExpiredMenuCannotBuyTimeBySwitching()
    {
        var host = new FlowHost();
        var repo = FlowSession("# wait_here\nflow_choose('side','选',['x'],['甲'],10000)").ContentRepository;
        var clock = new Deadline85();
        var s = new GameSession(new GameState(), repo, host, timeProvider: clock, capabilities: ConfigCapabilities("story.flow"));
        var run = s.StoryService.ExecuteAsync("wait_here");
        clock.Now = 10000;
        s.SetDisplayLanguage("zh-Hant");
        await run.WaitAsync(TimeSpan.FromSeconds(3));
        host.Choice.SetResult(0);
        Assert.Equal("timeout", s.State.Story.Variables["side"].Text);
        Assert.Equal(1, host.Calls);
    }

    [Fact]
    public async Task F85_B23_TradeRejectsPreSwitchAnswerThenCommitsExactlyOnce()
    {
        var host = new FlowHost();
        var s = FlowSession(OrderScript, host, tables: OrderTable);
        var material = s.ContentRepository.GetItem("healing_potion");
        s.State.Inventory.AddItem(material, 7);
        s.State.Currency.AddSilver(2500);
        var run = s.StoryService.ExecuteAsync("order");
        s.SetDisplayLanguage("zh-Hant");
        host.Choice.SetResult(0);
        await run;
        Assert.Equal("stale", Message(s, "deal"));
        Assert.Equal(2500, s.State.Currency.Silver);
        Assert.Equal(7, s.State.Inventory.GetStack(material).Quantity);
        Assert.Null(s.State.Story.Exchange("craft"));
        host.Choice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var next = s.StoryService.ExecuteAsync("order");
        host.Choice.SetResult(0);
        await next;
        s.SaveGameService.LoadSave(RoundTripTask(s));
        await s.StoryService.ExecuteAsync("order");
        Assert.Equal("replayed", Message(s, "deal"));
        Assert.Equal(500, s.State.Currency.Silver);
        Assert.Equal(1, s.State.Inventory.GetStack(material).Quantity);
        Assert.Equal(2, host.Calls);
    }

    [Fact]
    public async Task F85_B23_EncounterSwitchAndControlHaveSameDrawCooldownAndClaim()
    {
        static async Task<string> Scenario(bool change)
        {
            var rng = new RumorRandom(0);
            var s = RumorSession(rng);
            s.SetDisplayLanguage("zh-Hans");
            await s.StoryService.ExecuteAsync("draw", Visit("one"));
            if (change) s.SetDisplayLanguage("zh-Hant");
            var selected = RoundTripTask(s);
            Assert.False(Assert.Single(selected.StoryState!.Encounters!).Claimed);
            s.SaveGameService.LoadSave(selected);
            Assert.Equal(change ? "zh-Hant" : "zh-Hans", s.Display.Locale);
            await s.StoryService.ExecuteAsync("draw", Visit("one"));
            Assert.Equal("replayed", Message(s, "roll"));
            await s.StoryService.ExecuteAsync("draw", Visit("two"));
            Assert.Equal("bell", Message(s));
            await s.StoryService.ExecuteAsync("collect", Visit("one"));
            Assert.Equal("claimed", Message(s, "give"));
            if (change) s.SetDisplayLanguage("zh-Hans");
            s.SaveGameService.LoadSave(RoundTripTask(s));
            await s.StoryService.ExecuteAsync("collect", Visit("one"));
            Assert.Equal("closed", Message(s, "give"));
            await s.StoryService.ExecuteAsync("review", Visit("one"));
            Assert.Equal("fish", Message(s, "recorded"));
            Assert.Equal(1, s.State.Story.Variables["times"].Number);
            Assert.Equal(7, s.State.Currency.Silver);
            return $"{Assert.Single(rng.Bounds)}:{s.Sampling.Consumed}:{s.State.Currency.Silver}";
        }
        Assert.Equal(await Scenario(false), await Scenario(true));
    }

    [Theory]
    [InlineData(TeaDynamic)]
    [InlineData(TeaChoice)]
    public async Task F85_B24_RevealAndReceiptStayFrozenAfterRenameWhileNewMenuChanges(string story)
    {
        var host = new TeaHost();
        var rng = new TeaDraw(64);
        var s = TeaSession(host, TeaCheck, AllFacts, story: story, draws: rng, history: true);
        s.SetDisplayLanguage("zh-Hans");
        s.PartyService.Join("a", "ally_warrior");
        s.CharacterService.RenameCharacter("a", "旧客");
        var line = new ReadingLine(ReadingLayout.Body, [new("已见"), new("未读")], "");
        s.History.RecordDialogue(s.Generation, s.State.Party.GetMember("a").Name,
            ReadingPositions.ReadPrefix(line, new ReadingPositions(line).Boundary(2)));
        s.Settings.CheckDetail = CheckDisclosure.Name;
        var run = s.StoryService.ExecuteAsync("tea_visit");
        var oldPage = host.Page;
        var oldAnswer = host.Menu.Choice;
        host.Menu.Choice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.Contains("付银", host.Hint);
        s.SetDisplayLanguage("zh-Hant");
        await host.Menu.SecondMenu.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(oldPage.IsCurrent);
        Assert.Contains("付銀", host.Hint);
        Assert.Equal(0, rng.Count);
        oldAnswer.SetResult(1);
        host.Menu.Choice.SetResult(0);
        await run.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, rng.Count);
        Assert.Equal(16, s.State.Currency.Silver);
        s.CharacterService.RenameCharacter("a", "新客");
        s.Settings.CheckDetail = CheckDisclosure.Exact;
        s.SetDisplayLanguage("zh-Hans");
        var history = s.History.Snapshot();
        Assert.Contains(history, h => h.Heading == "旧客" && h.Text == "已见");
        Assert.DoesNotContain(history, h => h.Text.Contains("未读"));
        var paid = Assert.Single(history.Where(h => h.Receipt != null));
        Assert.Contains("付銀", paid.Quote);
        Assert.DoesNotContain("65%", paid.Quote);
        Assert.Contains("獲得 8 兩", paid.Receipt);
        s.Retire();
        Assert.Empty(s.History.Snapshot());
        Assert.Empty(TeaSession(new(), history: true).History.Snapshot());
        Assert.Throws<InvalidOperationException>(() => s.SetDisplayLanguage("zh-Hant"));
    }

    [Fact]
    public void F85_B24_UserTextInSaveIsNotReinterpreted()
    {
        var s = RumorSession();
        s.CharacterService.RenameCharacter("a", "@loc(prompt)");
        var save = RoundTripTask(s);
        s.SetDisplayLanguage("zh-Hant");
        s.SaveGameService.LoadSave(save);
        Assert.Equal("@loc(prompt)", s.Display.Name(s.State.Party.GetMember("a")));
        Assert.Equal("zh-Hant", s.Display.Locale);
    }
}
