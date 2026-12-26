using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    [Fact]
    public void F87_B27_RegionThenScriptThenDefaultAndExplicitFallback()
    {
        var pack = MediaPack("river","""
            [{"kind":"texture","key":"head/sign","required":true,"fallback":["head/spare"],
              "locales":{"zh-Hant":"head/hant","zh-Hant-TW":"head/broken","en":"head/absent","en-GB":"head/london"}}]
            ""","art/head/hant.png","art/head/broken.jpg","art/head/spare.png","art/head/london.png")
            with { EnableMediaLocales = true };
        var index = MediaContent(pack).BuildMediaIndex(_ => false, (_,p) => !p.EndsWith(".jpg"));
        MediaSelection Get(string? tag) => index.Resolve(MediaAssetKind.Texture,"head/sign",tag);
        Assert.Equal("art/head/hant.png", Get("zh_hant_TW").Source!.AssetPath);
        Assert.Equal("zh-Hant", Get("zh-Hant-TW").Locale);
        Assert.Equal("head/sign", Get("en-GB").Key);
        Assert.Equal("art/head/london.png", Get("en-GB").Source!.AssetPath);
        Assert.Same(Get(null), Get("en-US"));
        Assert.Same(Get(null), Get("ja"));
        Assert.Equal(1, Get(null).Source!.Candidate);
        Assert.Contains("无法解码", index.Entries.Single(e => e.Locale == "zh-Hant-TW").Diagnostic);
        Assert.Contains("locales.en", index.Entries.Single(e => e.Locale == "en").Diagnostic);
    }

    [Fact]
    public void F87_B27_LaterDeclarationReplacesLocalesAndCannotSubstituteForRequiredBase()
    {
        var a = MediaPack("one","""[{"kind":"texture","key":"head/stamp","locales":{"en":"head/ok"}}]""",
            "art/head/ok.png") with { EnableMediaLocales = true };
        var b = MediaPack("two","""[{"kind":"texture","key":"head/stamp","locales":{"ja":"head/ok"}}]""")
            with { EnableMediaLocales = true };
        var index = MediaContent(a,b).BuildMediaIndex(_ => false);
        Assert.Null(index.Resolve(MediaAssetKind.Texture,"head/stamp","en").Source);
        var hit = index.Resolve(MediaAssetKind.Texture,"head/stamp","ja-JP");
        Assert.Equal("two",hit.DeclaredBy);
        Assert.Equal("one",hit.Source!.ModId);
        File.WriteAllText(Path.Combine(b.DataDirectoryPath,"media-index.json"),
            """[{"kind":"texture","key":"head/stamp","required":true,"locales":{"ja":"head/ok"}}]""");
        Assert.Throws<ContentLoadException>(() => MediaContent(a,b).BuildMediaIndex(_ => false));
        Assert.NotNull(hit.Source);
    }

    [Theory]
    [InlineData("""{"zh-Hant":"head/sign","traditional_chinese":"head/other"}""")]
    [InlineData("""{"en":"head/../stolen"}""")]
    [InlineData("""{"en":"audio/ferry.wav"}""")]
    [InlineData("""{"bad/tag":"head/sign"}""")]
    [InlineData("""{"en":null}""")]
    [InlineData("""{}""")]
    public void F87_B27_RejectInvalidLocaleOrMediaPath(string locales)
    {
        var pack = MediaPack("river","""[{"kind":"texture","key":"head/sign","locales":""" + locales + "}]")
            with { EnableMediaLocales = true };
        Assert.Contains("locales", Assert.Throws<ContentLoadException>(() => MediaContent(pack)).Message);
    }

    [Fact]
    public void F87_B27_RequireOwnMediaMinorVersionAndStaticKind()
    {
        var pack = MediaPack("river","""[{"kind":"texture","key":"head/sign","locales":{"en":"head/en"}}]""");
        Assert.Contains("media.index 1.1", Assert.Throws<ContentLoadException>(() => MediaContent(pack)).Message);
        var movie = MediaPack("movie","""[{"kind":"video","key":"video/sign.ogv","locales":{"en":"video/en.ogv"}}]""");
        Assert.Throws<ContentLoadException>(() => MediaContent(movie with { EnableMediaLocales = true }));
    }

    [Fact]
    public void F87_B28_VoicesAreSeparateFromMusicAndExplicitOriginal()
    {
        var pack = MediaPack("voice","""
            [{"kind":"audio","key":"audio/call","locales":{"zh-Hant":"audio/dub","en":"audio/missing"}},
             {"kind":"audio","key":"audio/absent","locales":{"ja":"audio/dub"}}]
            ""","audio/dub.wav","audio/call.wav") with { EnableMediaLocales = true, EnableSoundBindings = true };
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath,"sound-bindings.json"),
            """[{"event":"dialogue","channel":"voice","key":"audio/call"}]""");
        var media = MediaContent(pack).BuildMediaIndex(_ => false);
        Assert.Equal(["zh-Hant"],media.VoiceLanguages);
        string? PathFor(string? tag) => media.Resolve(MediaAssetKind.Audio,"audio/call",tag).Source?.AssetPath;
        Assert.Equal("audio/call.wav", PathFor(null));
        Assert.Equal("audio/call.wav", PathFor(new DialogueLanguages(null,"original").VoiceLocale("zh-Hant")));
        Assert.Equal("audio/dub.wav", PathFor(new DialogueLanguages().VoiceLocale("zh-Hant-TW")));
        Assert.Equal("audio/call.wav", PathFor("en"));
        Assert.Null(media.Resolve(MediaAssetKind.Audio,"audio/absent","en").Source);
    }

    [Fact]
    public void F87_B28_GameScopedPreferencesPreserveLauncherAndOtherGameAndRecoverFromInvalidFields()
    {
        var store = new LauncherSettingsStore(CreateTempProjectDataRoot().LauncherSettingsPath);
        var prefs = LauncherLanguages.Empty.Apply("zh-Hant","first",null,new("english","original"))!
            .Apply("zh-Hant","second","zh-Hans",new("zh_Hant","muted"))!;
        store.Save(LauncherSettingsRecord.Empty with { Languages = prefs });
        var loaded = store.LoadForUpdate().Languages!;
        Assert.Equal(new DialogueLanguages("en","original"),loaded.DialogueFor("first"));
        Assert.Equal(new DialogueLanguages("zh-Hant","muted"),loaded.DialogueFor("second"));
        var switched = loaded.Apply("en","first",null)!;
        Assert.Equal("en", switched.ForGame("first"));
        Assert.Equal("original", switched.DialogueFor("first").Voice);
        Assert.Equal("zh-Hans", switched.ForGame("second"));
        Assert.Equal(new DialogueLanguages(), switched.Apply(null,"first",null,new())!.DialogueFor("first"));
        var recovered = System.Text.Json.JsonSerializer.Deserialize<LauncherLanguages>(
            """{"Games":{"first":"en"},"Dialogue":{"first":{"Subtitles":"../bad","Voice":"zh_hant"}}}""")!;
        Assert.Equal("en",recovered.ForGame("first"));
        Assert.Equal(new DialogueLanguages(null,"zh-Hant"),recovered.DialogueFor("first"));
    }

    private static ModContentInput Lines87()
    {
        var input = Language85(native:true) with
        {
            ConditionSource = new ReadingConditionSource(false, [], new Dictionary<string,ReadingStateField>())
                { Languages = true, StoryLanguages = true },
            EnableMediaIndex = true, EnableSoundBindings = true, EnableDialogueLines = true
        };
        WriteStory(input.ModDirectoryPath,"test.story","# test_story\n客：@loc(prompt)\n客：@loc(road)\n");
        File.WriteAllText(Path.Combine(input.DataDirectoryPath,"media-index.json"),Index57);
        File.WriteAllText(Path.Combine(input.DataDirectoryPath,"sound-bindings.json"),"""
            [{"event":"dialogue","speaker":"客","channel":"voice","key":"audio/wave"},
             {"event":"dialogue","line":"loc:test-base:prompt","channel":"voice","key":"audio/gap"},
             {"event":"dialogue","speaker":"客","line":"loc:test-base:prompt","channel":"voice","key":"audio/call"},
             {"event":"dialogue","speaker":"客","channel":"sfx","key":"audio/wave"}]
            """);
        return input;
    }

    [Fact]
    public void F87_B28_LineThenSpeakerFallbackIsIndependentForEachChannel()
    {
        var sounds = new JsonContentLoader().LoadFromMods([Lines87()]).Sounds;
        var first = new SoundContext(SoundEvent.Dialogue,Detail:"客",Line:"loc:test-base:prompt");
        Assert.Equal("audio/call",sounds.Resolve(first,SoundChannel.Voice)!.Tracks[0]);
        Assert.Equal("audio/wave",sounds.Resolve(first,SoundChannel.Sfx)!.Tracks[0]);
        Assert.Equal("audio/gap",sounds.Resolve(first with { Detail = "甲" },SoundChannel.Voice)!.Tracks[0]);
        Assert.Equal("audio/wave",sounds.Resolve(first with { Line = "loc:test-base:road" },SoundChannel.Voice)!.Tracks[0]);
        Assert.Null(sounds.Resolve(first with { Detail = "甲", Line = null },SoundChannel.Voice));
    }

    [Fact]
    public void F87_B28_WrongVersionUnknownLineOrNonDialogueCannotClaimVoice()
    {
        var loader = new JsonContentLoader();
        var pack = Lines87();
        Assert.Contains("1.1",Assert.Throws<ContentLoadException>(() =>
            loader.LoadFromMods([pack with { EnableDialogueLines = false }])).Message);
        var path = Path.Combine(pack.DataDirectoryPath,"sound-bindings.json");
        foreach (var row in new[]
        {
            """{"event":"dialogue","channel":"voice","line":"loc:test-base:unknown","key":"audio/wave"}""",
            """{"event":"rested","channel":"voice","line":"loc:test-base:prompt","key":"audio/wave"}"""
        })
        {
            File.WriteAllText(path,"["+row+"]");
            Assert.Contains("line",Assert.Throws<ContentLoadException>(() => loader.LoadFromMods([pack])).Message);
        }
    }

    private sealed class LinesHost87 : IRuntimeHost
    {
        internal List<DialogueContext> Lines { get; } = [];
        internal TaskCompletionSource First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ValueTask DialogueAsync(DialogueContext line, CancellationToken token)
        {
            Lines.Add(line);
            return new(First.Task);
        }
        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken token) => throw new NotSupportedException();
        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken token) => throw new NotSupportedException();
    }

    [Fact]
    public async Task F87_B28_SubtitlesCannotRekeyReplayOrChangeSpeakerIdentity()
    {
        var input = Lines87();
        WriteStory(input.ModDirectoryPath,"test.story",
            "# test_story\n客@loc(prompt)：@loc(prompt)\n客：@loc(prompt)\nchange_silver(9)\n");
        var host = new LinesHost87();
        var session = new GameSession(new GameState(),new JsonContentLoader().LoadFromMods([input]),host);
        session.SetDisplayLanguage("zh-Hans");
        session.SetSubtitleLanguage("zh-Hant-TW");
        var run = session.StoryService.ExecuteAsync("test_story");
        var current = Assert.Single(host.Lines);
        session.SetSubtitleLanguage(null);
        Assert.False(run.IsCompleted);
        Assert.Equal("客",current.Speaker);
        Assert.Equal("去哪兒",current.SpeakerLabel);
        Assert.Equal("去哪兒",current.Text);
        Assert.Equal("zh-Hant-TW",current.SubtitleLocale);
        Assert.Equal(0,session.State.Currency.Silver);
        host.First.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(2,host.Lines.Count);
        Assert.Equal("去哪儿",host.Lines[1].Text);
        Assert.All(host.Lines,line => Assert.Equal("loc:test-base:prompt",line.LineKey));
        Assert.Equal(9,session.State.Currency.Silver);
    }

    [Fact]
    public async Task F87_B28_SubtitlesCannotRestartTimedChoiceOrChangeItsLabels()
    {
        var host = new FlowHost();
        var repo = FlowSession("# wait_here\nflow_choose('side','选',['x'],['甲'],10000)").ContentRepository;
        var clock = new Deadline85();
        var session = new GameSession(new GameState(),repo,host,timeProvider:clock,capabilities:ConfigCapabilities("story.flow"));
        session.SetDisplayLanguage("zh-Hans");
        var run = session.StoryService.ExecuteAsync("wait_here");
        var ticket = session.Execution.Pending;
        long revision = session.DisplayRevision;
        clock.Now = 7000;
        session.SetSubtitleLanguage("en");
        Assert.Same(ticket,session.Execution.Pending);
        Assert.Equal(revision,session.DisplayRevision);
        Assert.Equal("选",host.Current!.PromptText);
        Assert.Equal(1,host.Calls);
        clock.Now = 10000;
        session.SetDisplayLanguage("zh-Hant");
        await run.WaitAsync(TimeSpan.FromSeconds(3));
        host.Choice.SetResult(0);
        Assert.Equal("timeout",session.State.Story.Variables["side"].Text);
        Assert.Equal("en",session.SubtitleLocale);
        Assert.Equal(1,host.Calls);
    }
}
