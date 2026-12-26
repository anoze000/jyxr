using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;
using Game.StoryDsl;

namespace Game.Tests;

public sealed class InstanceSourceTests
{
    [Fact]
    public async Task EquipIntervalsKeepSourcesSeparateThroughTransferAndSave()
    {
        var skill = new SpecialSkillDefinition("wind", "风", "", SpecialSkillIntent.Support, "", 2,
            new SkillCostDefinition(0, 0), new SkillTargetingDefinition(), "", "", null, []);
        var blade = TestContentFactory.CreateEquipment("blade");
        var coat = TestContentFactory.CreateEquipment("coat", EquipmentSlotType.Armor);
        var repository = TestContentFactory.CreateRepository(
            characters: [TestContentFactory.CreateCharacterDefinition("actor")],
            equipment: [blade, coat], specialSkills: [skill],
            storyScripts: [StoryCompiler.Compile("""
                # grant
                grant_equipment_skill('a', equipment_key('a', 'weapon'), 'wind', 2)
                grant_equipment_skill('a', equipment_key('a', 'armor'), 'wind', 4)
                """)]);
        var manifest = new ModManifest("river", "River", "1", ModType.Game, SaveImpact.Structural, Dependencies: [])
        {
            Capabilities = [new("skill.sources", "1.0")],
        };
        var mod = new ModContext(new ProjectDataRoot(AppContext.BaseDirectory), manifest.Id, manifest);
        var session = new GameSession(new GameState(), repository, capabilities: new ModLoadout(mod, []).Capabilities);
        session.PartyService.Join("a", "actor");
        session.PartyService.Join("b", "actor");
        var a = session.State.Party.GetMember("a");
        var b = session.State.Party.GetMember("b");
        var factory = session.State.EquipmentInstanceFactory;
        a.LearnSpecialSkill(skill);
        a.AddEquipmentInstance(factory.Create(blade));
        a.AddEquipmentInstance(factory.Create(coat));
        await session.StoryService.ExecuteAsync("grant");
        var list = a.GetBattleSpecialSkills();
        Assert.Equal(3, list.Select(s => s.CooldownKey).Distinct().Count());
        list[1].CurrentCooldown = 2;
        var moved = a.RemoveEquipment(EquipmentSlotType.Armor);
        Assert.Equal(2, a.GetBattleSpecialSkills().Count);
        Assert.Same(list[1], a.GetBattleSpecialSkills()[1]);
        Assert.Equal(2, list[1].CurrentCooldown);
        Assert.Single(a.SpecialSkills);
        Assert.False(session.CharacterService.CanForgetSkill(list[1]));
        b.AddEquipmentInstance(moved);
        var borrowed = Assert.Single(b.GetBattleSpecialSkills());
        Assert.Same(b, borrowed.Owner);
        Assert.Equal(4, borrowed.Level);
        Assert.Equal(moved.Id, borrowed.SourceEquipmentId);
        var copy = factory.Copy(moved);
        Assert.NotEqual(moved.Id, copy.Id);
        Assert.IsType<EquipmentInstanceInventoryEntry>(session.State.Inventory.AddEquipmentInstance(copy));
        var save = JsonSerializer.Deserialize<SaveGame>(
            JsonSerializer.Serialize(session.SaveGameService.CreateSave(), GameJson.Default), GameJson.Default)!;
        var old = new GameSession(new GameState(), repository);
        Assert.Throws<InvalidDataException>(() => old.SaveGameService.LoadSave(save));
        session.SaveGameService.LoadSave(save);
        var restored = session.State.Party.GetMember("a");
        Assert.Single(restored.GetSpecialSkills());
        Assert.Equal(list[1].SourceEquipmentId, restored.GetBattleSpecialSkills()[1].SourceEquipmentId);
        Assert.Equal(2, restored.GetBattleSpecialSkills()[1].Level);
        session.State.Inventory.RemoveEquipmentInstance(copy.Id);
        Assert.NotEqual(copy.Id, session.State.EquipmentInstanceFactory.Create(coat).Id);
    }
}
