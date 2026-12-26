using Game.Application.Formatters;
using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Expressions;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ModContentInput FeedbackData(string id, string rows)
    {
        var pack = MediaPack(id);
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "battle-feedback.json"), "[" + rows + "]");
        return pack with { EnableBattleFeedback = true };
    }

    private static BattleFeedbackFormatter FeedbackReader(string body, string locale = "zh") =>
        new(MediaContent(FeedbackData("reader", body)).Repository, new(RuleTextCatalog.Empty, locale));

    private static BattleUnit Fighter55(string id, int team, int x) =>
        new(id, TestContentFactory.CreateCharacterInstance(id,
            TestContentFactory.CreateCharacterDefinition("hero", new Dictionary<StatType,int>
                { [StatType.MaxHp] = 100, [StatType.MaxMp] = 100 })), team, new(x, 0));

    [Theory]
    [InlineData("stage", """{"slot":"log","event":"preview","text":"x"}""")]
    [InlineData("cross", """{"slot":"range","text":"{amount}"}""")]
    [InlineData("receipt", """{"slot":"float","event":"damaged","text":"{received}"}""")]
    [InlineData("bool", """{"slot":"log","event":"damaged","text":"{critical}"}""")]
    [InlineData("locale", """{"slot":"range","text":"{cells}","locales":{"en":"{hp}"}}""")]
    [InlineData("miss", """{"slot":"log","event":"buffApplied","match":"missing","text":"x"}""")]
    [InlineData("cap", """{"slot":"meter","source":"hp","maximum":0,"text":"{value}"}""")]
    [InlineData("badKey", """{"slot":"meter","source":"hp","key":"free","text":"{value}"}""")]
    [InlineData("buff", """{"slot":"meter","source":"buffTurns","key":"lost","maximum":3,"text":"{value}"}""")]
    [InlineData("state", """{"slot":"meter","source":"state","key":"scope:private","text":"{value}"}""")]
    [InlineData("write", """{"slot":"float","event":"healed","text":"x","action":"spend"}""")]
    [InlineData("style", """{"slot":"log","event":"healed","text":"x","style":"energy"}""")]
    [InlineData("slot", """{"slot":"0","text":"x"}""")]
    [InlineData("dupe", """{"slot":"range","text":"a"},{"slot":"range","text":"b"}""")]
    [InlineData("same", """{"slot":"range","text":"a","text":"b"}""")]
    [InlineData("move", """{"slot":"float","event":"moved","text":"x"}""")]
    public void Feedback55_RejectInvalidBindingsBeforePublishing(string id, string body)
    {
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(FeedbackData(id, body)));
        Assert.Contains("battle-feedback.json", error.Message);
        Assert.Contains(id, error.Message);
    }

    [Fact]
    public void Feedback55_WholeChannelReplacementRequiresLocalPermission()
    {
        var a = FeedbackData("a", """
            {"slot":"float","event":"damaged","text":"first","style":"critical"},
            {"slot":"log","event":"damaged","text":"kept"}
            """);
        var b = FeedbackData("b", """{"slot":"float","event":"damaged","text":"second"}""");
        var loaded = MediaContent(a,b);
        Assert.Single(loaded.Report.Warnings);
        Assert.Equal(["a","b"], loaded.Report.History("feedback","Float:Damaged:").Select(x=>x.ModId));
        var reader = new BattleFeedbackFormatter(loaded.Repository, new(RuleTextCatalog.Empty,"zh"));
        var output = reader.Committed(new(BattleFactKind.Damaged,"u"), "人");
        Assert.Equal(new BattleFeedback("kept","second",BattleFloatTextStyle.Normal), output);
        Assert.Contains("ui.battle.feedback", Assert.Throws<ContentLoadException>(() =>
            MediaContent(a, b with { EnableBattleFeedback = false })).Message);
        Assert.False(MediaContent().Repository.Feedback.Enabled);
    }

    private sealed class ShieldWindow : IBattleEventWindows
    {
        public int Amount;
        public bool IsCurrent { get; set; } = true;
        public bool TryRead(string key, bool requireWriter, out ExpressionValue value)
        {
            Assert.False(requireWriter);
            value = ExpressionValue.FromNumber(Amount);
            return key == "ward:shield";
        }
        public bool CanWrite(string key, ExpressionValue value) => throw new InvalidOperationException();
        public void Write(string key, ExpressionValue value) => throw new InvalidOperationException();
        public IDisposable? EnterAction() => throw new InvalidOperationException();
        public IDisposable? EnterHit() => throw new InvalidOperationException();
    }

    private static BattleFeedbackFormatter ShieldReader()
    {
        var meter = new FeedbackBinding(FeedbackSlot.Meter,
            new(TextSlot.Feedback,"meter","盾{value}/{max} {percent}",feedback:new(FeedbackSlot.Meter,null)),
            "ward", Match:"hero", Source:MeterSource.State, Key:"ward:shield");
        return new(MediaContent().Repository, new(RuleTextCatalog.Empty,"zh"), new([meter]));
    }

    [Fact]
    public void Feedback55_T3685_ClampedRatioRetainsValueAndCannotConsumeLayers()
    {
        var read = ShieldReader();
        var a = Fighter55("a",1,0);
        var b = Fighter55("b",2,1);
        var state = new BattleState(new BattleGrid(3,2), [a,b]);
        var layers = new BattleBuffInstance(new() { Id="layers", Name="层盾", IsDebuff=false },3,5,b.Id,0);
        a.TryApplyBuff(layers);
        var window = new ShieldWindow { Amount=110 };
        Assert.Equal("盾110/100 100%",read.Meter(a,window)!.Text);
        window.Amount=160;
        var full = read.Meter(a,window)!;
        Assert.Equal("盾160/100 100%",full.Text);
        Assert.Equal(1d,full.Ratio);
        Assert.Equal(19,a.TakeDamage(19));
        Assert.Equal(81,a.Hp);
        Assert.Equal(160,window.Amount);
        Assert.Equal(3,layers.Level);
        window.Amount=25;
        Assert.Equal(.25,read.Meter(a,window)!.Ratio);
        window.Amount=0;
        Assert.Null(read.Meter(a,window));
        window.Amount=-10;
        Assert.Null(read.Meter(a,window));
        window.Amount=99;
        window.IsCurrent=false;
        Assert.Null(read.Meter(a,window));
        window.IsCurrent=true;
        a.TakeDamage(81);
        Assert.Null(read.Meter(a,window));
        Assert.Same(b,state.GetUnit("b"));
    }

    [Fact]
    public void Feedback55_RangeCountsOccupiedCellsIncludingEmptyCenterWithoutPredictingHits()
    {
        var reader = FeedbackReader("""{"slot":"range","text":"{target}/{cells}/{allies}/{enemies}/{centers}"}""");
        var a = Fighter55("a",1,0);
        var b = Fighter55("b",2,2);
        var field = new BattleState(new BattleGrid(5,3), [a,b]);
        var center = new GridPosition(1,0);
        HashSet<GridPosition> centers = [center,b.Position];
        HashSet<GridPosition> area = [a.Position,b.Position,b.Position,center];
        Assert.Null(reader.Range(field,a,center,centers,area));
        a.ActionGauge=100;
        Assert.True(new BattleEngine().BeginAction(field,a.Id).Success);
        Assert.Equal("范围预览：—/3/1/1/2",reader.Range(field,a,center,centers,area));
        Assert.Null(reader.Range(field,a,null,centers,area));
        Assert.Null(reader.Range(field,a,a.Position,centers,area));
        Assert.Null(reader.Range(field,b,center,centers,area));
        Assert.Equal(100,b.Hp);
        Assert.Empty(a.AbilityUsageCounts);
    }

    [Fact]
    public void Feedback55_ReceiptsRemainDistinctEvenWhenTargetHasSinceChanged()
    {
        var r = FeedbackReader("""
            {"slot":"log","event":"damaged","text":"{name}:{requested}/{incoming}/{amount}/{dealt}/{critical|暴|普}"},
            {"slot":"log","event":"damageRouted","text":"{assigned}/{actual}/{remaining}"},
            {"slot":"log","event":"damageAbsorbed","text":"{spent}/{prevented}/{remaining}"},
            {"slot":"log","event":"resourceSettled","text":"{requested}/{paid}/{received}/{overflow}/{clipped}"},
            {"slot":"log","event":"defeatPrevented","text":"{before}/{after}/{incoming}/{spent}"},
            {"slot":"log","event":"buffApplied","text":"{level}/{turns}/{source}"},
            {"slot":"log","event":"buffRemoved","text":"{outcome}/{turns}"}
            """);
        string? Line(BattleFact f) => r.Committed(f,"{amount}")?.Log;
        Assert.Equal("{amount}:50/20/8/13/暴",Line(new(BattleFactKind.Damaged,"t",
            damage:new(8,true) { Receipt = new(50,20,8,13) })));
        Assert.Equal("18/5/32",Line(new(BattleFactKind.DamageRouted,"t"){Route=new("ally",50,32,0,[new("p",18,5)])}));
        Assert.Equal("3/12/20",Line(new(BattleFactKind.DamageAbsorbed,"t"){Absorption=new("mp",32,3,3,12,20)}));
        Assert.Equal("20/10/4/6/2",Line(new(BattleFactKind.ResourceSettled,"t"){Flow=new("a","b","hp","gain",20,10,10,4,6,0,2,0)}));
        Assert.Equal("29/1/87/3",Line(new(BattleFactKind.DefeatPrevented,"t"){Life=new("limit","s",1,29,1,87,3)}));
        Assert.Equal("2/3/a",Line(new(BattleFactKind.BuffApplied,"t"){BuffChange=new("added","a",null,9,9,2,3)}));
        Assert.Equal("—/—/—",Line(new(BattleFactKind.BuffApplied,"t")));
        Assert.Equal("dispelled/0",Line(new(BattleFactKind.BuffRemoved,"t"){BuffChange=new("dispelled","a",null,0,0,0,0)}));
        Assert.Null(Line(new(BattleFactKind.Healed,"t")));
    }

    [Fact]
    public void Feedback55_LanguageFallbackAndSignedMpUseRecordedValues()
    {
        var r = FeedbackReader("""
            {"slot":"float","event":"mpDamaged","text":"内力{amount}","locales":{"en":"MP {amount}/{current}"},"style":"mana"}
            ""","en_US");
        Assert.Equal(new BattleFeedback(null,"MP -9/41",BattleFloatTextStyle.Mana),
            r.Committed(new(BattleFactKind.MpDamaged,"t",resource:new(-9,41)),"T"));
        Assert.Equal("MP -4/—",r.Committed(new(BattleFactKind.MpDamaged,"t",detail:"a:b:4"),"T")!.Float);
    }
}
