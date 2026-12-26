using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string VisualIndex = """
        [{"kind":"frames","key":"bird","action":"fly","direction":"right","frames":[
          {"image":"bird/a","ms":50},{"image":"bird/gap","ms":45},
          {"image":"bird/b","fallback":["bird/a"],"ms":70,"x":3,"y":-2}]}]
        """;
    private const string Idle56 = """{"actor":"ally_warrior","pose":"idle","key":"bird","action":"fly"}""";
    private const string Fx56 = """{"kind":"external","skill":"basic_attack","moment":"impact","anchor":"cells","key":"bird","action":"fly"}""";

    private static ModContentInput VisualPack(string id, string body, bool assets = true)
    {
        var pack = MediaPack(id, assets ? VisualIndex : null, "art/bird/a.png");
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath,"battle-visuals.json"), "[" + body + "]");
        return pack with { EnableBattleVisuals = true };
    }

    [Theory]
    [InlineData("character", "ally_warrior", "notFound")]
    [InlineData("frames", "bird", "missing")]
    [InlineData("action", "fly", "notFound")]
    [InlineData("pose", "idle", "cast")]
    [InlineData("number", "idle", "0")]
    [InlineData("mirror", "}", ",\"mirror\":false}")]
    [InlineData("direction", "}", ",\"direction\":\"up\"}")]
    [InlineData("status", "}", ",\"buff\":\"missing\"}")]
    [InlineData("priority", "}", ",\"priority\":4}")]
    [InlineData("bounds", "}", ",\"x\":4097}")]
    [InlineData("layer", "}", ",\"layer\":9}")]
    [InlineData("mixed", "}", ",\"anchor\":\"caster\"}")]
    [InlineData("data", "}", ",\"damage\":100}")]
    [InlineData("double", "}", ",\"pose\":\"move\"}")]
    public void Visual56_ActorRegistrationRejectsInvalidRows(string tag, string from, string to)
    {
        var pack = VisualPack(tag,Idle56.Replace(from,to));
        Assert.Contains("battle-visuals.json", Assert.Throws<ContentLoadException>(()=>MediaContent(pack)).Message);
    }

    [Theory]
    [InlineData("kind", "external", "internal")]
    [InlineData("skill", "basic_attack", "notFound")]
    [InlineData("phase", "impact", "preview")]
    [InlineData("anchor", "cells", "near")]
    [InlineData("compat", "}", ",\"buff\":\"mist\"}")]
    public void Visual56_SkillRegistrationChecksResolvedKindAndMoment(string tag, string from, string to)
    {
        var pack = VisualPack(tag,Fx56.Replace(from,to));
        Assert.Contains("battle-visuals.json",Assert.Throws<ContentLoadException>(()=>MediaContent(pack)).Message);
    }

    [Fact]
    public void Visual56_BindingsAreLocalAndOverridesAreAtomic()
    {
        var a = VisualPack("one",Fx56.Replace("}",",\"x\":40}"));
        var b = VisualPack("two",Fx56,false);
        var content = MediaContent(a,b);
        Assert.Single(content.Report.Warnings);
        Assert.Equal(["one","two"],content.Report.History("visual","skill:External:basic_attack:Impact:Cells:0").Select(o=>o.ModId));
        var cast = new BattleSkillCastInfo("original","basic_attack","same",SkillKind.External,false,null,null,null);
        Assert.Equal(0,Assert.Single(content.Repository.Visuals.Resolve(cast)).Clip.X);
        Assert.Empty(content.Repository.Visuals.Resolve(cast with { ResolvedSkillKind=SkillKind.Special }));
        Assert.Empty(content.Repository.Visuals.Resolve(cast with { BaseSkillId="basic_attack", ResolvedSkillId="legend" }));
        Assert.Contains("ui.battle.visuals",Assert.Throws<ContentLoadException>(() =>
            MediaContent(a,b with { EnableBattleVisuals = false })).Message);
        Assert.Throws<ContentLoadException>(()=>MediaContent(VisualPack("dup",Idle56 + "," + Idle56)));
        Assert.False(MediaContent().Repository.Visuals.Enabled);
    }

    [Fact]
    public void Visual56_ImpactLayersCoexistAndDirectionsKeepMissingFrames()
    {
        var pack = VisualPack("chime",string.Join(",",Fx56,
            Fx56.Replace("}",",\"layer\":-12}"), Fx56.Replace("impact","finish")));
        var content = MediaContent(pack);
        var effects = content.Repository.Visuals.Resolve(new BattleSkillCastInfo("basic_attack",
            "basic_attack","title",SkillKind.External,false,null,null,null));
        Assert.Equal([-12,0], effects.Where(f=>f.Moment==VisualMoment.Impact).Select(f=>f.Clip.Layer));
        Assert.Single(effects.Where(f=>f.Moment==VisualMoment.Finish));
        var clip = effects[0].Clip;
        var index = content.BuildMediaIndex(_=>false);
        var options = clip.Candidates(BattleFacing.Left).ToArray();
        Assert.Equal(("left",false),options[0]);
        Assert.Equal(("right",true),options[1]);
        var frames = index.Frames(clip.Key,clip.Action,options[1].Direction);
        Assert.Equal([50,45,70],frames.Select(x=>x.Milliseconds));
        Assert.Null(frames[1].Source);
        Assert.Equal(1,frames[2].Source!.Candidate);
        Assert.Equal(("right",false),Assert.Single((clip with { Direction=VisualDirection.Right, Mirror=false })
            .Candidates(BattleFacing.Left)));
    }

    [Fact]
    public void Visual56_OverlappingTransformsRestoreTheSurvivingFormThenBase()
    {
        var unit = new BattleUnit("copy",TestContentFactory.CreateCharacterInstance("guest",
            TestContentFactory.CreateCharacterDefinition("ally_warrior",new Dictionary<StatType,int>
                { [StatType.MaxHp]=150 })),2,new(1,0));
        var clip = new VisualClip("body","rest",VisualDirection.Facing,true,0,0,0);
        var visuals = new BattleVisualCatalog([
            new("ally_warrior", BattlePose.Idle,null,0,clip),
            new("ally_warrior", BattlePose.Hit,null,0,clip with { Action="recoil" }),
            new("ally_warrior", BattlePose.Idle,"a",5,clip with { Action="bird" }),
            new("ally_warrior", BattlePose.Idle,"b",20,clip with { Action="moon" })],[]);
        void Add(string id) => unit.TryApplyBuff(new(new(){Id=id,Name=id,IsDebuff=false},1,3,unit.Id,0));
        var before = visuals.Resolve(unit);
        Add("b"); Add("a");
        Assert.Equal("moon",visuals.Resolve(unit)!.Idle!.Action);
        Assert.Null(visuals.Resolve(unit)!.Hit);
        unit.RemoveBuffs(x=>x.Definition.Id=="b");
        Assert.Equal("bird",visuals.Resolve(unit)!.Idle!.Action);
        unit.RemoveBuffs(_=>true);
        Assert.Equal(before,visuals.Resolve(unit));
        Assert.Equal("recoil",visuals.Resolve(unit)!.Hit!.Action);
        Assert.Equal(150,unit.Hp);
    }
}
