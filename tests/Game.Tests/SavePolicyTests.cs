using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ModContext LanternMain()
    {
        var owner = CreateContext(CreateTempProjectDataRoot(),"lantern",ModType.Game,[]);
        var policy = JsonSerializer.Deserialize<SavePolicy>("""
            {"manualSlots":30,"upgrades":[{"from":"1.0","internalSkills":[{"old":"formerly","new":"lake"}],
              "bonuses":[{"old":"formerly","new":"lake"}],"fields":[{"old":"old","new":"new"}],
              "drop":["obsolete"],"fill":["bonus"]}]}
            """,GameJson.Default);
        return owner with { Manifest = owner.Manifest with
        {
            Version="2.0", Saves=policy,
            Capabilities=[new("save.policy","1.0"),new("state.scoped","1.0")],
            States=[new("new","save","int",JsonSerializer.SerializeToElement(0),"story"),
                new("bonus","round","int",JsonSerializer.SerializeToElement(3),"story")]
        }};
    }

    [Fact]
    public void R5_RegistryReadsDeclaredPolicyAndRefusesDuplicateRules()
    {
        var root=CreateTempProjectDataRoot();
        var dir=Path.Join(root.ModsDirectoryPath,"lantern");
        Directory.CreateDirectory(Path.Join(dir,"data"));
        var manifest=Path.Join(dir,"mod.json");
        const string sample="""
            {"id":"lantern","name":"Lantern","version":"2.0","type":"game","dependencies":[],"saveImpact":"structural",
             "capabilities":[{"id":"save.policy","minVersion":"1.0"}],"saves":{"manualSlots":30,"upgrades":[{"from":"1.0"}]}}
            """;
        File.WriteAllText(manifest,sample);
        var mod=Assert.Single(new ModRegistry(root).DiscoverMods());
        Assert.Equal(30,new ModLoadout(mod,[]).StoragePaths.ManualSlots);
        Assert.Equal("1.0",Assert.Single(mod.Manifest.Saves!.Upgrades!).From);
        File.WriteAllText(manifest,sample.Replace("\"from\":","\"From\":\"0.9\",\"from\":"));
        Assert.Throws<InvalidOperationException>(()=>ModRegistry.LoadMod(root,dir));
    }

    [Fact]
    public void T24_SixIndependentFilesShrinkAndReenableWithoutDeleting()
    {
        var ctx=LanternMain();
        var paths=new ModLoadout(ctx,[]).StoragePaths;
        var slots=new[] { 1,20,21,30 };
        var files=slots.Select(paths.GetSaveSlotPath).Append(paths.AutoSavePath).Append(paths.QuickSavePath).ToArray();
        Assert.Equal(6,files.Distinct().Count());
        for (int i=0;i<files.Length;i++) AtomicTextFile.Create(files[i],i.ToString());
        foreach (int n in new[]{0,31}) Assert.Throws<ArgumentOutOfRangeException>(()=>paths.GetSaveSlotPath(n));
        var reduced=new ModLoadout(ctx with { Manifest=ctx.Manifest with { Saves=null } },[]).StoragePaths;
        Assert.Equal(20,reduced.ManualSlots);
        foreach (int n in new[]{21,30}) Assert.Throws<ArgumentOutOfRangeException>(()=>reduced.GetSaveSlotPath(n));
        Assert.Throws<IOException>(()=>AtomicTextFile.Create(files[3],"overwrite"));
        for (int i=0;i<files.Length;i++) Assert.Equal(i.ToString(),File.ReadAllText(files[i]));
    }

    [Theory]
    [InlineData("31")]
    [InlineData("addon")]
    [InlineData("optional")]
    [InlineData("future")]
    [InlineData("conflict")]
    [InlineData("cycle")]
    [InlineData("unknown")]
    public void R5_RejectInvalidPolicyBeforeLoading(string reason)
    {
        var owner=LanternMain().Manifest;
        var rule=Assert.Single(owner.Saves!.Upgrades!);
        var invalid=reason switch
        {
            "31" => owner with { Saves=new(31) },
            "addon" => owner with { Type=ModType.Addon },
            "optional" => owner with { Capabilities=[new("save.policy","1.0",true)] },
            "future" => owner with { Saves=new(20,[new("3.0")]) },
            "conflict" => owner with { Saves=new(30,[rule with { Bonuses=[new("a","b"),new("c","b")] }]) },
            "cycle" => owner with { Saves=new(30,[rule with { InternalSkills=[new("a","b"),new("b","a")] }]) },
            _ => owner with { Saves=new(30,[rule with { Fill=["unknown"] }]) }
        };
        Assert.Throws<InvalidOperationException>(invalid.Validate);
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("missing")]
    [InlineData("collision")]
    [InlineData("field")]
    [InlineData("foreign")]
    [InlineData("noRegret")]
    [InlineData("unknownVersion")]
    [InlineData("oldSchema")]
    [InlineData("futureSchema")]
    [InlineData("malformedVersion")]
    [InlineData("addon")]
    public void R5_T3543_T3544_T3654_T3683_ValidateCopyAcrossAllContainers(string reason)
    {
        var main=LanternMain();
        main.Manifest.Validate();
        var loadout=new ModLoadout(main,[]);
        var repo=new JsonContentLoader().LoadFromMods([TableBase]);
        repo.InternalSkills.Add("lake",TestContentFactory.CreateInternalSkill("lake"));
        repo.ExternalSkills.Add("formerly",TestContentFactory.CreateExternalSkill("formerly"));
        repo.Characters.Add("plain",TestContentFactory.CreateCharacterDefinition("plain"));
        var session=new GameSession(new GameState(),repo,capabilities:loadout.Capabilities);
        session.PartyService.Join("first","plain");
        session.PartyService.Join("away","plain");
        var state=session.State;
        session.PartyService.Leave("away");
        var blade=repo.Equipments["iron_blade"];
        EquipmentInstance Create(string id="formerly") => state.EquipmentInstanceFactory.Create(blade,
            [new SkillBonusModifierAffix(id,ModifierValue.Add(12))]);
        state.Party.GetMember("first").AddEquipmentInstance(Create());
        state.Inventory.AddEquipmentInstance(Create());
        state.Chest.Inventory.AddEquipmentInstance(Create(reason=="missing"?"missing":"formerly"));
        var snapshot=session.SaveGameService.CreateSave();
        var values=new List<ModValueRecord>
        {
            new("lantern:old","save",1,"int",JsonSerializer.SerializeToElement(7)),
            new("lantern:obsolete","save",1,"int",JsonSerializer.SerializeToElement(5))
        };
        if (reason=="field") values.Add(new("lantern:new","save",1,"int",JsonSerializer.SerializeToElement(11)));
        var save=snapshot with
        {
            Location=snapshot.Location with {CurrentMapId="sample_map"},ModValues=values,
            Version=reason switch { "oldSchema"=>SaveGame.MinSupportedVersion-1,
                "futureSchema"=>SaveGame.CurrentVersion+1, _=>snapshot.Version },
            Adventure=snapshot.Adventure with {Round=4,NoRegret=reason=="noRegret"},
            Characters=snapshot.Characters.Select(c=>c with { ExternalSkills=[new("formerly",1,0,true)],InternalSkills=reason=="collision"
                ? [new("formerly",1,0,true),new("lake",1,0,false)] : [new("formerly",1,0,true)] }).ToArray()
        };
        Assert.Equal(2,save.Characters.Count);
        Assert.Contains("away",save.Party.ReserveIds);
        var before=JsonSerializer.Serialize(save,GameJson.Default);
        var src=new List<ModVersionReference>{new(reason=="foreign"?"other":"lantern",
            reason=="unknownVersion"?"2.1":reason=="malformedVersion"?"?":"1.0",SaveImpact.Structural)};
        if (reason=="addon") src.Add(new("extra","1.0",SaveImpact.Gameplay));
        Assert.True(SavePolicy.RequiresUpgrade(loadout,src));
        Assert.False(SavePolicy.RequiresUpgrade(loadout,loadout.CreateVersionReferences()));
        var oldProfile=session.Profile.HighestRound;
        if (reason!="valid")
        {
            var failure=Assert.Throws<InvalidDataException>(()=>SavePolicy.Prepare(session,loadout,src,save));
            if (reason=="missing")
            {
                Assert.Contains("箱子",failure.Message);
                Assert.Contains("词位1",failure.Message);
                Assert.Contains("missing",failure.Message);
            }
        }
        else
        {
            var copy=SavePolicy.Prepare(session,loadout,src,save);
            Assert.Equal(9,copy.Changes.Count);
            var sandbox=new GameSession(new GameState(),repo,capabilities:loadout.Capabilities);
            sandbox.SaveGameService.LoadSave(copy.Save);
            var read=sandbox.SaveGameService.CreateSave();
            Assert.All(read.Characters,c=>Assert.Equal("lake",Assert.Single(c.InternalSkills).InternalSkillDefinitionId));
            Assert.All(read.Characters,c=>Assert.Equal("formerly",Assert.Single(c.ExternalSkills).ExternalSkillDefinitionId));
            Assert.Contains("away",read.Party.ReserveIds);
            static IEnumerable<EquipmentRecord> Gear(SaveGame s)=>s.Characters.SelectMany(c=>c.EquippedItems.Values)
                .Concat(s.Inventory.Entries.Concat(s.Chest!.Inventory.Entries)
                    .OfType<EquipmentInstanceInventoryEntryRecord>().Select(x=>x.Equipment));
            Assert.Equal(Gear(save).Select(x=>x.Id),Gear(read).Select(x=>x.Id));
            Assert.Equal(3,Gear(read).Count());
            Assert.All(Gear(read),eq=>Assert.Equal(new SkillBonusModifierAffix("lake",ModifierValue.Add(12)),
                Assert.Single(eq.ExtraAffixes)));
            Assert.Equal(7,copy.Save.ModValues!.Single(v=>v.Key=="lantern:new").Value.GetInt32());
            Assert.Equal(3,copy.Save.ModValues!.Single(v=>v.Key=="lantern:bonus").Value.GetInt32());
            Assert.DoesNotContain(copy.Save.ModValues!,v=>v.Key=="lantern:obsolete");
        }
        Assert.Equal(before,JsonSerializer.Serialize(save,GameJson.Default));
        Assert.Same(state,session.State);
        Assert.Equal(oldProfile,session.Profile.HighestRound);
    }

    [Fact]
    public void R5_T3545_MissingAmountMustNotTurnIntoAnExplicitZero()
    {
        const string raw = """
            {"SaveGame":{"Chest":{"Inventory":{"Entries":[{"Equipment":{"Id":"e71","EquipmentDefinitionId":"blade",
            "ExtraAffixes":[{"type":"skill_bonus_modifier","SkillId":"lake","Value":{"Op":"add","Delta":0}}]}}]}}}}
            """;
        SavePolicy.CheckPayload(raw);
        SavePolicy.CheckPayload("""{"Flags":{"red":1,"Red":2,"type":"skill_bonus_modifier"}}""");
        Assert.Throws<InvalidDataException>(()=>SavePolicy.CheckPayload(raw.Replace("\"Delta\":0","\"Delta\":0,\"delta\":1")));
        var error=Assert.Throws<InvalidDataException>(()=>SavePolicy.CheckPayload(raw.Replace(",\"Delta\":0","")));
        Assert.Contains("Chest",error.Message);
        Assert.Contains("e71",error.Message);
        Assert.Contains("ExtraAffixes[1]",error.Message);
    }
}
