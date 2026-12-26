using Game.Application;
using Game.Application.Formatters;
using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ModContentInput PanelData(string id, string body)
    {
        var pack = MediaPack(id);
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "info-panels.json"), "[" + body + "]");
        return pack with { EnableInfoPanels = true };
    }

    private static InfoPanelFormatter Reader(GameState state, string body, string language = "zh") =>
        new(state, MediaContent(PanelData("rules", body)).Repository, new(RuleTextCatalog.Empty, language));

    private const string ActorRow = """{"key":"core","page":"character","text":"{name} {level}"}""";

    [Theory]
    [InlineData(ActorRow + "," + ActorRow)]
    [InlineData("""{"page":"character","text":"bad","key":"a","list":"party"}""")]
    [InlineData("""{"page":"journal","key":"a","text":"{time}"}""")]
    [InlineData("""{"page":"journal","key":"a","list":"journal","text":"{entry}","sort":"level"}""")]
    [InlineData("""{"page":"equipment","key":"a","text":"{hp}"}""")]
    [InlineData("""{"page":"skill","key":"a","text":"{cost}"}""")]
    [InlineData("""{"page":"map","key":"a","text":"{slots}","detail":"x"}""")]
    [InlineData("""{"page":"equipment","key":"a","text":"{rank}","when":"!active"}""")]
    [InlineData("""{"page":"skill","key":"a","text":"a","detailLocales":{"en":"x"}}""")]
    [InlineData("""{"page":"skill","key":"a","text":"{active|yes|no}","action":"equip"}""")]
    [InlineData("""{"page":"character","key":"a","text":"a","detail":"{stat.1}"}""")]
    [InlineData("""{"page":"0","key":"a","text":"a"}""")]
    [InlineData("""{"page":"character","key":"a","text":"a","when":"!!hasSkills"}""")]
    [InlineData("""{"page":"journal","key":"a","text":"x","text":"y"}""")]
    public void Panel54_BadPanelStopsPublication(string body)
    {
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(PanelData("wrong", body)));
        Assert.Contains("info-panels.json", error.Message);
        Assert.Contains("wrong", error.Message);
    }

    [Fact]
    public void Reading75_ItemRowsFollowTheStackWithoutImplicitInspection()
    {
        var state = new GameState();
        var item = new NormalItemDefinition { Id = "pill", Name = "药丸", Type = ItemType.Utility, ConsumeOnUse = false };
        var stack = state.Inventory.AddItem(item, 2);
        var reader = Reader(state, """{"page":"item","key":"supply","text":"{name} × {quantity}"}""");
        var row = Assert.Single(reader.Item(stack));
        Assert.Equal("药丸 × 2", row.Text);
        Assert.Null(row.InspectionPackage);
        Assert.Empty(reader.Item(state.Inventory.AddItem(TestContentFactory.CreateEquipment("sword"), 1)));
        state.Inventory.RemoveItem(item, 2);
        var next = state.Inventory.AddItem(item, 1);
        Assert.Empty(reader.Item(stack));
        Assert.NotEqual(row.Identity, Assert.Single(reader.Item(next)).Identity);
    }

    [Fact]
    public void CharacterRows_OnlyExposeTheRequestedDirectionAndActivePair()
    {
        var state = new GameState();
        var definition = TestContentFactory.CreateCharacterDefinition("keeper");
        var a = TestContentFactory.CreateCharacterInstance("east", definition);
        var b = TestContentFactory.CreateCharacterInstance("west", definition);
        state.Party.AddMember(a);
        state.Party.AddMember(b);
        state.Party.SetRelation(a.Id, "mentor", b.Id, true, false);
        var reader = Reader(state, """
            {"page":"character","key":"a","list":"relations","relation":"other","text":"{name}"},
            {"page":"character","key":"b","list":"relations","relation":"mentor","text":"{owner} → {id}"}
            """);
        var row = Assert.Single(reader.Character(a));
        Assert.Contains("west", row.Text);
        Assert.Equal("east", row.Identity.Source);
        Assert.Empty(reader.Character(b));
        Assert.Empty(reader.Character(TestContentFactory.CreateCharacterInstance("east", definition)));
        state.Party.MoveToReserves(b.Id);
        Assert.Empty(reader.Character(a));
    }

    [Theory]
    [InlineData("""{"page":"character","key":"r","list":"relations","text":"{name}"}""")]
    [InlineData("""{"page":"character","key":"r","list":"relations","relation":"mentor","text":"{hp}"}""")]
    [InlineData("""{"page":"character","key":"r","relation":"mentor","text":"{name}"}""")]
    public void RelationFieldsRequireExplicitListAndKind(string body) =>
        Assert.Throws<ContentLoadException>(() => MediaContent(PanelData("wrong", body)));

    [Fact]
    public void Reading75_TalentIdentityIncludesTheOwner()
    {
        var definition = TestContentFactory.CreateCharacterDefinition("keeper");
        var a = TestContentFactory.CreateCharacterInstance("east", definition);
        var b = TestContentFactory.CreateCharacterInstance("west", definition);
        var talent = new TalentDefinition { Id = "light", Name = "灯火" };
        Assert.True(a.LearnTalent(talent));
        var reader = Reader(new(), """
            {"page":"character","key":"talent","list":"talents","when":"unlocked","text":"{owner} · {name}"}
            """);
        var row = Assert.Single(reader.Character(a));
        Assert.Contains("灯火", row.Text);
        Assert.Empty(reader.Character(b));
        Assert.True(b.LearnTalent(talent));
        Assert.NotEqual(row.Identity, Assert.Single(reader.Character(b)).Identity);
    }

    [Theory]
    [InlineData("""{"page":"item","key":"item","text":"{instance}"}""")]
    [InlineData("""{"page":"item","key":"item","text":"{name}","when":"equipped"}""")]
    [InlineData("""{"page":"character","key":"gift","list":"talents","text":"{hp}"}""")]
    [InlineData("""{"page":"character","key":"gift","list":"talents","text":"{name}","sort":"level"}""")]
    [InlineData("""{"page":"skill","key":"gift","list":"talents","text":"{name}"}""")]
    public void Reading75_RejectUnpublishedFieldsAndLists(string body) =>
        Assert.Throws<ContentLoadException>(() => MediaContent(PanelData("wrong", body)));

    [Fact]
    public void Panel54_IndependentAuthorizationAndWholeRowOverride()
    {
        var a = PanelData("first", ActorRow);
        var b = PanelData("second", """{"key":"core","page":"character","text":"B"}""");
        var loaded = MediaContent(a, b);
        Assert.Single(loaded.Report.Warnings);
        Assert.Equal(["first","second"], loaded.Report.History("panel", "character:core").Select(r => r.ModId));
        Assert.Equal("second", Assert.Single(loaded.Repository.Panels.Lines(InfoPage.Character)).ModId);
        Assert.Equal("test-base", loaded.Repository.Panels.Source("externalSkill","basic_attack"));
        Assert.Contains("ui.panels", Assert.Throws<ContentLoadException>(() =>
            MediaContent(a, b with { EnableInfoPanels = false })).Message);
        Assert.False(MediaContent().Repository.Panels.Has(InfoPage.Character));
    }

    [Fact]
    public void Panel54_BattleValuesAndConditionsUseTheBoundUnit()
    {
        var actor = TestContentFactory.CreateCharacterInstance("holder",
            TestContentFactory.CreateCharacterDefinition("templ", new Dictionary<StatType,int>
                { [StatType.MaxHp] = 200, [StatType.Bili] = 60 }));
        var unit = new BattleUnit("u", actor, 1, new(0,0));
        unit.TakeDamage(50);
        var reader = Reader(new(), """
            {"page":"character","key":"state","text":"{hp}/{maxHp} {hpPercent}","when":"inBattle","order":-1},
            {"page":"character","key":"stat","text":"{base.Bili} → {stat.Bili}","detail":"{sources.Bili}"},
            {"page":"character","key":"empty","when":"!hasEquipment","text":"空"}
            """);
        Assert.Equal(["60 → 60","空"], reader.Character(actor).Select(row => row.Text));
        var rows = reader.Character(actor,unit);
        Assert.Equal(["150/200 75%","60 → 60","空"], rows.Select(row => row.Text));
        Assert.Equal("基础值", rows[1].Detail);
        Assert.Equal(150, unit.Hp);
    }

    [Fact]
    public void Panel54_StackDoesNotInventIdentityOrSpendAnInstanceNumber()
    {
        var state = new GameState();
        var equipment = TestContentFactory.CreateEquipment("blade");
        var stack = state.Inventory.AddItem(equipment, 2);
        var reader = Reader(state, """
            {"page":"equipment","key":"stack","when":"!single","text":"{source} {quantity} {instance}"},
            {"page":"equipment","key":"piece","when":"single","text":"{instance}"}
            """);
        Assert.Equal("背包合栈 2 —", Assert.Single(reader.Stack(stack)).Text);
        Assert.Equal(1, state.EquipmentInstanceFactory.NextNumber);
        state.Inventory.RemoveItem(equipment, 2);
        state.Inventory.AddItem(equipment, 3);
        Assert.Empty(reader.Stack(stack));
    }

    [Fact]
    public void Panel54_ReorderPreservesExactOccurrenceAndNewPage()
    {
        var state = new GameState();
        for (int i = 0; i < 11; i++) state.Journal.Append(state.Clock, "同地 {name} [b]");
        var reader = Reader(state, """
            {"page":"journal","key":"history","list":"journal","sort":"reverse","text":"{entry}","detail":"{number}","detailLocales":{"en":"No. {number}"}}
            """, "en-US");
        var cursor = new InfoCursor();
        cursor.Replace(reader.Journal());
        Assert.Equal(3, cursor.Pages);
        Assert.True(cursor.Select(cursor.Visible.Last().Identity));
        var prior = cursor.Current!;
        Assert.Equal("No. 7", prior.Detail);
        Assert.Equal("同地 {name} [b]", prior.Text);
        state.Journal.Append(state.Clock, "新纪录");
        cursor.Replace(reader.Journal());
        Assert.Equal(prior, cursor.Current);
        Assert.Equal(2, cursor.Page);
        Assert.True(cursor.Move(1));
        Assert.False(cursor.Move(1));
        Assert.False(cursor.Select(prior.Identity));
        Assert.True(cursor.Move(-1));
        cursor.Replace([cursor.Rows[0]]);
        Assert.Equal(1, cursor.Page);
        Assert.Single(cursor.Visible);
        cursor.Replace([]);
        Assert.Null(cursor.Current);
        Assert.False(cursor.Move(1));
        Assert.Equal(0, cursor.Pages);
    }

    [Theory]
    [InlineData("事件文字","事件文字")]
    [InlineData("  ","地点文字")]
    public void Panel54_HoverUsesChosenEventAndDiscardedMapCannotRebind(string description, string expected)
    {
        var map = new MapDefinition { Id = "inn", Name = "旅馆", Locations = [
            new MapLocationDefinition { Id = "door", Description = "地点文字", Events = [
                new MapEventDefinition { Id = "enter", Description = description,
                    Action = new Game.Expressions.ExpressionParser().ParseCall("probe()", "panel") }
            ] }
        ] };
        var session = new GameSession(new(), TestContentFactory.CreateRepository(maps:[map]));
        var marker = Assert.Single(session.MapService.EnterMap("inn").Locations);
        var reader = Reader(session.State, """
            {"page":"map","key":"event","text":"{event} {description}"},
            {"page":"map","key":"time","text":"{hours} 小时","when":"hasTravel"}
            """);
        var time = session.State.Clock.ToRecord();
        for (int i = 0; i < 3; i++)
        {
            var rows = reader.Map(marker,"门",session.MapService.PreviewInteractionConsumedTimeSlots(marker));
            Assert.Equal(["enter " + expected, "2 小时"],rows.Select(row => row.Text));
        }
        Assert.Equal(time,session.State.Clock.ToRecord());
        var another = new GameState();
        another.Location.ChangeMap("inn");
        Assert.Empty(Reader(another, """{"page":"map","key":"e","text":"{event}"}""").Map(marker,"门",1));
    }

    [Theory]
    [InlineData(1,"1个时辰")]
    [InlineData(12,"1天")]
    [InlineData(25,"2天1个时辰")]
    public void Panel54_TravelUnitsFollowTheExistingClock(int slots, string expected) =>
        Assert.Equal(expected, InfoPanelFormatter.FormatTravel(slots));
}

public sealed partial class BattleEngineTests
{
    [Fact]
    public void Panel54_SameNameEquipmentAndSkillOriginsStaySeparate()
    {
        var art = CreateCustomSpecialSkill("wind","mutual_destruction_sword");
        var first = TestContentFactory.CreateEquipment("blade") with { Name = "同名" };
        var second = TestContentFactory.CreateEquipment("coat", EquipmentSlotType.Armor) with { Name = "同名" };
        var state = new GameState();
        var actor = TestContentFactory.CreateCharacterInstance("owner", TestContentFactory.CreateCharacterDefinition(
            "hero",equipment:[first,second],specialSkills:[art]),state.EquipmentInstanceFactory);
        state.Party.AddMember(actor);
        var worn = actor.EquippedItems.Values.ToArray();
        actor.GrantEquippedSkill(worn[0].Id,art,2);
        actor.GrantEquippedSkill(worn[1].Id,art,4);
        var pack = TestContentFactory.CreateRepository();
        InfoLine Line(InfoPage page, InfoList list, string text) => new("one",page,list,0,InfoSort.Natural,null,
            new(TextSlot.Panel,"one",text,page:page,list:list),null,"notes");
        var pages = new InfoPanelCatalog([
            Line(InfoPage.Character, InfoList.Skills, "{sourceId}"),
            Line(InfoPage.Equipment, InfoList.Self, "{source} {instance}"),
            Line(InfoPage.Skill, InfoList.Self, "{source} {sourceId}")]);
        var reader = new InfoPanelFormatter(state, pack, new(RuleTextCatalog.Empty, "zh"), pages);
        var cursor = new InfoCursor();
        cursor.Replace(reader.Character(actor));
        Assert.Equal(3, cursor.Rows.Select(row => row.Identity).Distinct().Count());
        Assert.True(cursor.Select(cursor.Rows.Single(row => row.Text == worn[0].Id).Identity));
        var selected = cursor.Current;
        var secondArt = actor.GetBattleSpecialSkills().Single(s => s.SourceEquipmentId == worn[1].Id);
        Assert.Contains(worn[1].Id, Assert.Single(reader.Skill(secondArt)).Text);
        var removed = actor.RemoveEquipment(EquipmentSlotType.Armor);
        state.Inventory.AddEquipmentInstance(removed);
        cursor.Replace(reader.Character(actor));
        Assert.Equal(selected, cursor.Current);
        Assert.Empty(reader.Skill(secondArt));
        Assert.Equal("背包单件 " + removed.Id, Assert.Single(reader.Equipment(removed)).Text);
        Assert.Equal(actor.Name + " " + worn[0].Id, Assert.Single(reader.Equipment(worn[0])).Text);
    }
}
