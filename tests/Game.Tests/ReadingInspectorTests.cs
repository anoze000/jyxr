using Game.Application;
using Game.Application.Formatters;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Expressions;
using Game.Presentation.Reading;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static InspectionTarget Note65(string key, InspectionLayer? parent = null,
        int? delay = 500, Func<ReadingLine?>? read = null) =>
        new(new("leaf", "note", key), null, "同名", new(delay), read ?? (() => Line65(key)), parent);

    private static ReadingLine Line65(string text) => new(ReadingLayout.Hint, [new(text)], "");

    [Theory]
    [InlineData(0)]
    [InlineData(500)]
    [InlineData(1500)]
    public void Inspect65_OneHoverPerOccurrenceAndTransit(int delay)
    {
        var ui = new ReadingInspector();
        int reads = 0;
        var source = Note65("one", delay: delay, read: () => { reads++; return Line65("注"); });
        ui.Hover(source);
        Assert.Empty(ui.Layers);
        if (delay > 0)
        {
            ui.Advance(delay - 1);
            ui.Hover(source);
            Assert.Empty(ui.Layers);
        }
        ui.Advance(1);
        var layer = Assert.Single(ui.Layers);
        ui.Advance(3000);
        Assert.Equal(1, reads);
        ui.Hover(null);
        ui.Advance(100);
        ui.Advance(6000, layer);
        Assert.Same(layer, Assert.Single(ui.Layers));
        ui.Advance(ReadingInspector.TransitMs);
        Assert.Empty(ui.Layers);
    }

    [Fact]
    public void Inspect65_ChangingTargetRestartsAndPinCancelsDelay()
    {
        var ui = new ReadingInspector();
        ui.Hover(Note65("a"));
        ui.Advance(480);
        var b = Note65("b");
        ui.Hover(b);
        ui.Advance(30);
        Assert.Empty(ui.Layers);
        ui.Inspect(b, true);
        var layer = Assert.Single(ui.Layers);
        Assert.True(layer.Pinned);
        ui.Hover(Note65("c"));
        ui.Advance(3000);
        Assert.Same(layer, Assert.Single(ui.Layers));
        ui.Inspect(b, true);
        Assert.False(layer.Pinned);
        ui.Hover(null);
        ui.Advance(800);
        Assert.Empty(ui.Layers);
    }

    [Fact]
    public void Inspect65_OverridesManualOnlyScrollAndPageLoss()
    {
        var ui = new ReadingInspector { DelayOverrideMs = 0 };
        ui.Hover(Note65("manual", delay: null));
        ui.Advance(2000);
        Assert.Empty(ui.Layers);
        ui.Hover(Note65("fast"));
        ui.Advance(0);
        Assert.Single(ui.Layers);
        ui.Scroll(null);
        Assert.Empty(ui.Layers);
        ui.Automatic = false;
        var item = Note65("quiet");
        ui.Hover(item);
        ui.Advance(2000);
        Assert.Empty(ui.Layers);
        ui.Inspect(item);
        Assert.True(Assert.Single(ui.Layers).Pinned);
        ui.ToggleMode();
        Assert.Empty(ui.Layers);
        ui.Inspect(null);
        Assert.NotNull(ui.Notice);
        ui.Inspect(item);
        ui.Back();
        Assert.True(ui.Continuous);
        ui.Back();
        Assert.False(ui.Continuous);
        ui.Automatic = true;
        ui.Hover(item);
        ui.Reset();
        ui.Advance(10000);
        Assert.Empty(ui.Layers);
    }

    [Fact]
    public void Inspect65_SiblingChangeDetachesOldDescendantsAndCycleReturnsToAncestor()
    {
        var ui = new ReadingInspector();
        ui.Inspect(Note65("a"));
        var a = ui.Layers[0];
        ui.Inspect(Note65("b", a));
        var b = ui.Layers[1];
        ui.Inspect(Note65("c", b));
        ui.Inspect(Note65("d", a));
        ui.Inspect(Note65("late", b));
        Assert.Equal(["a", "d"], ui.Layers.Select(l => l.Source.Term.Key));
        ui.Inspect(Note65("a", ui.Layers[^1]) with { Instance = "other" });
        ui.Inspect(Note65("a", ui.Layers[^1]) with { Term = new("other", "note", "a") });
        Assert.Equal(4, ui.Layers.Count);
        ui.Inspect(Note65("a", ui.Layers[^1]));
        Assert.Same(a, Assert.Single(ui.Layers));
    }

    [Fact]
    public void Inspect65_LimitChecksDisclosureBeforeSummaryAndKeepsReturnPath()
    {
        var ui = new ReadingInspector();
        for (int i = 0; i < 6; i++) ui.Inspect(Note65("n" + i, ui.Layers.LastOrDefault()));
        ui.Inspect(Note65("secret", ui.Layers[^1], read: () => null));
        Assert.DoesNotContain("secret", ui.Notice!);
        bool known = true;
        ui.Inspect(Note65("summary", ui.Layers[^1], read: () => known ? Line65("summary") : null));
        Assert.Contains("summary", ui.Notice!);
        Assert.Equal(6, ui.Layers.Count);
        known = false;
        ui.Refresh();
        Assert.Null(ui.Notice);
        ui.Back();
        Assert.Null(ui.Notice);
        Assert.Equal(5, ui.Layers.Count);
    }

    [Theory]
    [InlineData(1160,720,1150,710,false)]
    [InlineData(270,160,265,157,true)]
    public void Inspect65_AnchorsStayOnScreenOrUseCompactNavigation(int w, int h, int x, int y, bool compact)
    {
        var anchor = new InspectionBox(x,y,4,3);
        var box = InspectionLayout.Place(w,h,anchor,true,[],out var single);
        Assert.Equal(compact,single);
        Assert.InRange(box.X,0,w-box.Width);
        Assert.InRange(box.Y,0,h-box.Height);
        if (!compact) Assert.False(anchor.Overlaps(box));
    }

    private static ModManifest InspectManifest65() => ReadingManifest() with
    {
        Capabilities = [new("ui.conditions","1.0"),new("ui.rich-text","1.0"),
            new("state.scoped","1.0"),new("ui.inspection","1.0")]
    };

    private const string Notes65 = """
        {"id":"note","contexts":["game"],"fallback":"注","parts":[
            {"text":"第一","term":"leaf:place:pier"},{"text":"第二","term":"leaf:place:pier","inspect":"click"},
            {"text":"第三","term":"leaf:place:pier","inspect":"off"},
            {"text":"第四","term":"leaf:place:none","optional":true}]},
        {"id":"pier","contexts":["game"],"defines":"place:pier","reveal":"leaf:open",
         "fallback":"受限备用","parts":["余银",{"value":"silver"}]}
        """;

    [Fact]
    public void Inspect65_LiveDisclosureParentExpiryAndSlotReplacement()
    {
        var session = ReadSession(RichPack(Notes65, manifest: InspectManifest65()));
        var frame = session.Conditions.Capture(ReadingContext.Game);
        var binding = Assert.IsAssignableFrom<IInspectableText>(frame.BindText("leaf:note"));
        var runs = binding.Render(ReadingLayout.Body).Runs;
        Assert.Equal(500, runs[0].Inspection?.DelayMs);
        Assert.Null(runs[1].Inspection!.DelayMs);
        Assert.Null(runs[2].Term);
        Assert.Null(runs[3].Term);
        var ui = new ReadingInspector();
        ui.Inspect(Note65("a", read: () => binding.Describe(runs[0].Term!)));
        int reads = 0;
        ui.Inspect(Note65("b", ui.Layers[0], read: () => { reads++; return Line65("child"); }));
        session.ModState.BindPreferences(null, _ => { });
        session.ModState.SetRule("leaf:active",ExpressionValue.FromBoolean(false));
        ui.Refresh();
        Assert.Empty(ui.Layers);
        Assert.Equal(1, reads);
        Assert.Null(session.Conditions.Capture(ReadingContext.Game).BindText("leaf:note")
            .Render(ReadingLayout.Body).Runs[0].Term);
        session.ReplaceState(new GameState());
        Assert.Null(binding.Describe(runs[0].Term!));
        Assert.Equal("—",frame.BindText("leaf:pier").Render(ReadingLayout.Hint).PlainText);
    }

    [Fact]
    public void Inspect65_HistoryReadsOnlyTheRecordedValue()
    {
        var session = ReadSession(RichPack("""
            {"id":"then","contexts":["history"],"defines":"item:old","fallback":"旧物",
             "parts":[{"value":"input_number('layer')"}]}
            """, manifest: InspectManifest65()));
        var values = new Dictionary<string,ExpressionValue> { ["layer"] = ExpressionValue.FromNumber(3) };
        var binding = (IInspectableText)session.Conditions.Capture(ReadingContext.History,values).BindText("leaf:then");
        values.Clear();
        var term = new ReadingTerm("leaf","item","old");
        Assert.Equal("3",binding.Describe(term)!.PlainText);
        Assert.Null(session.Conditions.Capture(ReadingContext.History).Inspect(term));
    }

    [Theory]
    [InlineData("\"inspect\":\"both\",\"delayMs\":-1")]
    [InlineData("\"inspect\":\"click\",\"delayMs\":0")]
    [InlineData("\"display\":\"script\"")]
    [InlineData("\"inspect\":\"anything\"")]
    public void Inspect65_RejectsInvalidTriggerOrDisplay(string bad)
    {
        Assert.Throws<ContentLoadException>(() => MediaContent(RichPack(
            Notes65.Replace("\"inspect\":\"off\"",bad), manifest: InspectManifest65())));
    }

    [Fact]
    public void Inspect65_OptInIsLocalAndOldDefinitionsHaveNoAction()
    {
        Assert.Throws<ContentLoadException>(() => MediaContent(RichPack(Notes65)));
        var session = ReadSession(RichPack(Invitation));
        var binding = session.Conditions.Capture(ReadingContext.Game, new Dictionary<string, ExpressionValue>
            { ["guest"] = ExpressionValue.FromString("甲") }).BindText("leaf:notice");
        var run = binding.Render(ReadingLayout.Body).Runs.Last();
        Assert.NotNull(run.Term);
        Assert.Null(run.Inspection);
    }

    [Fact]
    public void Inspect65_PinnedBuffFollowsExactSourceAndRespectsPublicMeter()
    {
        var unit = Fighter55("a",1,0);
        var other = Fighter55("b",2,1);
        var battle = new BattleState(new BattleGrid(3,2),[unit,other]);
        var buff = new BattleBuffInstance(new() { Id="guard", Name="护体", IsDebuff=false },2,5,"a",0);
        unit.TryApplyBuff(buff);
        var binding = new FeedbackBinding(FeedbackSlot.Meter,
            new(TextSlot.Feedback,"meter","护体{value}层",feedback:new(FeedbackSlot.Meter,null)),
            "leaf", Source:MeterSource.BuffLevel, Key:"guard");
        var repo = MediaContent().Repository;
        var frame = new GameSession(new GameState(),repo).Conditions.Capture(ReadingContext.Game);
        BattleFeedbackFormatter Meter(FeedbackBinding row) => new(repo,new(RuleTextCatalog.Empty,"zh"),new([row]));
        var meter = Meter(binding);
        Assert.Null(frame.InspectMeter(Meter(binding with { Tooltip = false }),battle,unit,buff));
        var ui = new ReadingInspector();
        ui.Inspect(Note65("shield",read: () => frame.InspectMeter(meter,battle,unit,buff)));
        Assert.Equal("护体2层",Assert.Single(ui.Layers).Line.PlainText);
        buff.Strengthen(1,0);
        ui.Refresh();
        Assert.Equal("护体3层",Assert.Single(ui.Layers).Line.PlainText);
        unit.RemoveBuffs(b => b == buff);
        unit.TryApplyBuff(new BattleBuffInstance(buff.Definition,4,5,"b",1));
        ui.Refresh();
        Assert.Empty(ui.Layers);
    }

    [Fact]
    public void Inspect65_AWaitingChildCannotOutliveItsDisclosure()
    {
        var ui = new ReadingInspector();
        bool shown = true;
        ui.Inspect(Note65("parent",read: () => shown ? Line65("public") : null));
        ui.Hover(Note65("child",ui.Layers[0],read: () => throw new InvalidOperationException("expired")));
        shown = false;
        ui.Advance(500);
        Assert.Empty(ui.Layers);
    }

    [Fact]
    public void Inspect65_SameNameEquipmentAndDuplicateOrRetiredRows()
    {
        var state = new GameState();
        var blade = TestContentFactory.CreateEquipment("blade") with { Name = "同名" };
        var coat = TestContentFactory.CreateEquipment("coat",EquipmentSlotType.Armor) with { Name = "同名" };
        var actor = TestContentFactory.CreateCharacterInstance("owner",TestContentFactory.CreateCharacterDefinition(
            "hero",equipment:[blade,coat]),state.EquipmentInstanceFactory);
        state.Party.AddMember(actor);
        var pack = PanelData("rules","""
            {"key":"gear","page":"character","list":"equipment","text":"{name}","detail":"{instance}"}
            """) with { ConditionSource = ModStateDeclaration.ReadingSource(InspectManifest65()) };
        var content = MediaContent(pack).Repository;
        var session = new GameSession(state,content);
        var reader = new InfoPanelFormatter(state,content,new(RuleTextCatalog.Empty,"zh"));
        var frame = session.Conditions.Capture(ReadingContext.Game);
        var rows = reader.Character(actor);
        Assert.Equal(2,rows.Count);
        Assert.Single(rows.Select(r => r.Text).Distinct());
        var id = actor.EquippedItems[EquipmentSlotType.Armor].Id;
        var chosen = rows.Single(r => r.Detail == id);
        Assert.Equal("rules",chosen.InspectionPackage);
        Assert.Null(frame.InspectRow(chosen.Identity,() => [chosen,chosen]));
        var ui = new ReadingInspector();
        ui.Inspect(Note65("gear",read: () => frame.InspectRow(chosen.Identity,() => reader.Character(actor))));
        Assert.Equal(id,Assert.Single(ui.Layers).Line.PlainText);
        actor.RemoveEquipment(EquipmentSlotType.Armor);
        ui.Refresh();
        Assert.Empty(ui.Layers);
    }
}
