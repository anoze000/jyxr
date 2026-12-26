using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model.Skills;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string Index57 = """
        [{"kind":"audio","key":"audio/call"},{"kind":"audio","key":"audio/wave","fallback":["audio/call"]},
         {"kind":"audio","key":"audio/gap"},{"kind":"texture","key":"head/boat"}]
        """;
    private const string Voice57 = """{"event":"cast","channel":"voice","key":"audio/call","kind":"external","skill":"basic_attack"}""";

    private static ModContentInput Sounds57(string id, string body, bool assets = true)
    {
        var pack = MediaPack(id, assets ? Index57 : null, "audio/call.wav");
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath,"sound-bindings.json"), "[" + body + "]");
        return pack with { EnableSoundBindings = true };
    }

    [Theory]
    [InlineData("preview","cast","preview")]
    [InlineData("number","cast","1")]
    [InlineData("channel","voice","music")]
    [InlineData("absent","audio/call","audio/unknown")]
    [InlineData("texture","audio/call","head/boat")]
    [InlineData("kind","external","internal")]
    [InlineData("id","basic_attack","absent")]
    [InlineData("half","\"kind\":\"external\",","")]
    [InlineData("actor","}",",\"actor\":\"absent\"}")]
    [InlineData("status","}",",\"buff\":\"burning\"}")]
    [InlineData("scene","}",",\"scene\":\"map\"}")]
    [InlineData("speaker","}",",\"speaker\":\"A\"}")]
    [InlineData("negative","}",",\"delayMs\":-1}")]
    [InlineData("long","}",",\"delayMs\":10001}")]
    [InlineData("plays","}",",\"plays\":2}")]
    [InlineData("arbitrary","}",",\"damage\":1}")]
    [InlineData("duplicate","}",",\"event\":\"impact\"}")]
    public void Sound57_InvalidSelectorsCannotReplacePublishedContent(string id,string from,string to)
    {
        var pack = Sounds57(id, Voice57.Replace(from,to));
        Assert.Contains("sound-bindings.json", Assert.Throws<ContentLoadException>(() => MediaContent(pack)).Message);
    }

    [Theory]
    [InlineData("battle","\"scene\":\"unknown\"")]
    [InlineData("map","\"delayMs\":10")]
    [InlineData("menu","\"plays\":-1")]
    [InlineData("shop","\"next\":[\"audio/call\",\"audio/not-indexed\"]")]
    [InlineData("menu","\"actor\":\"ally_warrior\"")]
    public void Sound57_RejectsInvalidMusic(string scene,string extra)
    {
        var row = $$"""{"event":"{{scene}}","channel":"music","key":"audio/call",{{extra}}}""";
        Assert.Contains("sound-bindings.json",Assert.Throws<ContentLoadException>(()=>MediaContent(Sounds57(scene,row))).Message);
    }

    [Fact]
    public void Sound57_ResolvedSkillAndActorTakePriorityPerChannel()
    {
        var pack = Sounds57("cast",Voice57 + """
            ,{"event":"cast","channel":"voice","key":"audio/gap"}
            ,{"event":"cast","channel":"voice","key":"audio/wave","actor":"ally_warrior"}
            ,{"event":"cast","channel":"voice","key":"audio/wave","actor":"ally_warrior","kind":"external","skill":"basic_attack","delayMs":10000}
            ,{"event":"cast","channel":"sfx","key":"audio/call","restart":true}
            """);
        var catalog = MediaContent(pack).Repository.Sounds;
        var cast = new BattleSkillCastInfo("other","basic_attack","display",SkillKind.External,false,null,null,null);
        var ctx = SoundContext.FromFact(new BattleFact(BattleFactKind.SkillCast,"u",skillCast:cast),"ally_warrior")!.Value;
        Assert.Equal(10000,catalog.Resolve(ctx,SoundChannel.Voice)!.DelayMs);
        Assert.True(catalog.Resolve(ctx,SoundChannel.Sfx)!.Restart);
        Assert.Equal("audio/call",catalog.Resolve(ctx with { Actor="other" },SoundChannel.Voice)!.Tracks[0]);
        Assert.Equal("audio/wave",catalog.Resolve(ctx with { Kind=SkillKind.Internal },SoundChannel.Voice)!.Tracks[0]);
        Assert.Equal("audio/gap",catalog.Resolve(ctx with { Actor=null,Detail="other" },SoundChannel.Voice)!.Tracks[0]);
        Assert.Null(catalog.Resolve(ctx with { Event=SoundEvent.Impact },SoundChannel.Sfx));
        Assert.Null(SoundContext.FromFact(new BattleFact(BattleFactKind.ActionStarted,"u"),"ally_warrior"));
    }

    [Fact]
    public void Sound57_StatusAndDialogueMatchOnlyTheirEvent()
    {
        var catalog = MediaContent(Sounds57("buff","""
            {"event":"buffApplied","channel":"sfx","key":"audio/wave","buff":"burning"},
            {"event":"dialogue","channel":"voice","key":"audio/call","speaker":"客"}
            """)).Repository.Sounds;
        var ctx = SoundContext.FromFact(new BattleFact(BattleFactKind.BuffApplied,"u",detail:"burning"),"guest")!.Value;
        Assert.NotNull(catalog.Resolve(ctx,SoundChannel.Sfx));
        Assert.Null(catalog.Resolve(ctx with { Event=SoundEvent.BuffRemoved },SoundChannel.Sfx));
        Assert.Null(catalog.Resolve(ctx with { Detail="other" },SoundChannel.Sfx));
        Assert.NotNull(catalog.Resolve(new(SoundEvent.Dialogue,Detail:"客"),SoundChannel.Voice));
        Assert.Null(catalog.Resolve(new(SoundEvent.Dialogue,Detail:"客人"),SoundChannel.Voice));
    }

    [Fact]
    public void Sound57_OptionalSilenceAndOrderedAlternatives()
    {
        var content = MediaContent(Sounds57("music","""
            {"event":"battle","channel":"music","key":"audio/gap","next":["audio/wave","audio/call"],"plays":3}
            """));
        var binding=content.Repository.Sounds.Resolve(new(SoundEvent.Battle, Detail:"any"),SoundChannel.Music)!;
        Assert.Equal(3,binding.Plays);
        Assert.Equal(["audio/gap","audio/wave","audio/call"],binding.Tracks);
        var media=content.BuildMediaIndex(_=>false);
        Assert.Null(media.Resolve(MediaAssetKind.Audio,binding.Tracks[0]).Source);
        Assert.Equal(1,media.Resolve(MediaAssetKind.Audio,binding.Tracks[1]).Source!.Candidate);
    }

    [Fact]
    public void Sound57_BindingsRequireLocalPermissionAndRecordWholeRowOverrides()
    {
        Assert.False(MediaContent().Repository.Sounds.Enabled);
        var a=Sounds57("a",Voice57.Replace("}",",\"delayMs\":50}"));
        var b=Sounds57("b",Voice57,false);
        var content=MediaContent(a,b);
        Assert.Single(content.Report.Warnings);
        Assert.Equal(["a","b"],content.Report.History("sound","Voice:Cast:External:0::basic_attack").Select(row=>row.ModId));
        Assert.Equal(0,content.Repository.Sounds.Resolve(new(SoundEvent.Cast,null,"basic_attack",SkillKind.External),SoundChannel.Voice)!.DelayMs);
        Assert.Contains("ui.sound.bindings",Assert.Throws<ContentLoadException>(()=>MediaContent(a,b with {EnableSoundBindings=false})).Message);
        Assert.Throws<ContentLoadException>(()=>MediaContent(Sounds57("duplicate",Voice57+","+Voice57)));
    }
}
