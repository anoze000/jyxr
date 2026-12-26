using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Tests;

public sealed partial class MiniGameServiceTests
{
    private static GameSession Training(int stat, int? leader = null, int cap = 100)
    {
        var baseSession=CreateSession(stat,stat);
        var state=baseSession.State;
        if (leader is { } value)
        {
            var party=new Party();
            var def=TestContentFactory.CreateCharacterDefinition("first",new Dictionary<StatType,int>
                { [StatType.Shenfa]=value, [StatType.Bili]=value });
            party.AddMember(TestContentFactory.CreateCharacterInstance("first",def));
            party.AddMember(state.Party.GetMember(Party.HeroCharacterId));
            state.SetParty(party);
        }
        return new GameSession(state,baseSession.ContentRepository,config:new GameConfig
        {
            MiniGameMaxAttribute = cap,
            StrengthTrainingItemIds = baseSession.Config.StrengthTrainingItemIds,
        },
            capabilities:ModSystemTests.ConfigCapabilities("rules.training"));
    }

    private static async Task Train(GameSession s, LightnessTrainingHost host, string exercise, string recipient,
        string step, string full)
    {
        var dispatcher=new StoryCommandDispatcher(s,host);
        await dispatcher.ExecuteCommandAsync("train_growth", [ExpressionValue.FromString(exercise), ExpressionValue.FromString(recipient),
            ExpressionValue.FromString(step), ExpressionValue.FromString(full)],default);
    }

    [Theory]
    [InlineData("qinggong","clip",100)]
    [InlineData("dianxue","clip",100)]
    [InlineData("qinggong","threshold",104)]
    [InlineData("dianxue","threshold",104)]
    public async Task T851_T879_OneStepThenStop(string exercise,string step,int expected)
    {
        var s=Training(99);
        var light=exercise=="qinggong";
        var key=light?"lightness_training":"strength_training";
        var host=new LightnessTrainingHost(2){StrengthScore=4};
        s.State.MiniGame.SetPracticePoints(key,95);
        await Train(s,host,exercise,"hero",step,"accumulate");
        Assert.Equal(0,s.State.MiniGame.GetPracticePoints(key));
        Assert.Equal(expected,s.State.Party.Members[0].GetBaseStat(light?StatType.Shenfa:StatType.Bili));
        await Train(s,host,exercise,"hero",step,"accumulate");
        Assert.Equal(4,s.State.MiniGame.GetPracticePoints(key));
        Assert.Equal(expected,s.State.Party.Members[0].GetBaseStat(light?StatType.Shenfa:StatType.Bili));
    }

    [Theory]
    [InlineData("hero","qinggong",30,35)]
    [InlineData("leader","qinggong",35,0)]
    [InlineData("hero","dianxue",20,25)]
    [InlineData("leader","dianxue",25,0)]
    public async Task T852_T880_BindBaseAttributeAndRecipient(string recipient,string exercise,int expected,int points)
    {
        var light=exercise=="qinggong";
        var s=Training(40,light?30:20);
        var key=light?"lightness_training":"strength_training";
        s.State.MiniGame.SetPracticePoints(key,light?31:21);
        await Train(s,new LightnessTrainingHost(2){StrengthScore=4},exercise,recipient,"clip","keep");
        var stat=light?StatType.Shenfa:StatType.Bili;
        Assert.Equal(40,s.State.Party.GetMember(Party.HeroCharacterId).GetBaseStat(stat));
        Assert.Equal(expected,s.State.Party.Members[0].GetBaseStat(stat));
        Assert.Equal(points,s.State.MiniGame.GetPracticePoints(key));
    }

    [Theory]
    [InlineData("qinggong","accumulate",19)]
    [InlineData("qinggong","keep",15)]
    [InlineData("dianxue","clear",0)]
    public async Task T878_FullPractice(string exercise,string full,int expected)
    {
        var s=Training(100);
        var key=exercise=="qinggong"?"lightness_training":"strength_training";
        s.State.MiniGame.SetPracticePoints(key,15);
        await Train(s,new LightnessTrainingHost(2){StrengthScore=4},exercise,"hero","threshold",full);
        Assert.Equal(expected,s.State.MiniGame.GetPracticePoints(key));
        Assert.Equal(100,s.State.Party.Members[0].GetBaseStat(StatType.Bili));
        Assert.Equal(100,s.State.Party.Members[0].GetBaseStat(StatType.Shenfa));
    }

    [Theory]
    [InlineData(13,6)]
    [InlineData(14,12)]
    [InlineData(15,2)]
    [InlineData(20,1)]
    [InlineData(25,2)]
    public async Task T845_T846_AuthorReceivesSecondsAndAwardsOnlyOneTier(int seconds,int expected)
    {
        var host=new LightnessTrainingHost(seconds);
        var s=ModSystemTests.TrainingStory(host);
        await s.StoryService.ExecuteAsync("train");
        Assert.Equal(1,host.RunCount);
        Assert.Equal(expected,s.State.Currency.Silver);
        Assert.Empty(s.State.Inventory.Entries);
        Assert.Equal(seconds*2,s.State.MiniGame.GetPracticePoints("lightness_training"));
        Assert.True(s.State.Story.TryGetVariable("held",out var fact));
        Assert.Equal(seconds,fact.Number);
    }

    [Fact]
    public async Task ChangedLeaderCannotCollectOldTraining()
    {
        var s=Training(40,30);
        var target=s.State;
        var host=new LightnessTrainingHost(5){OnDialogue=()=>target.SetParty(CreateSession(30).State.Party)};
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Train(s,host,"qinggong","leader","threshold","keep"));
        Assert.Empty(target.Inventory.Entries);
        Assert.Empty(target.MiniGame.PracticePoints);
    }
}

public sealed partial class ModSystemTests
{
    internal static GameSession TrainingStory(IRuntimeHost host)
    {
        var input=GrowthInput("[]","""
            # train
            train_lightness('leader','clip','keep','held')
            if held <= 13
              change_silver(6)
            elif held == 14
              change_silver(12)
            elif held < 20
              change_silver(2)
            elif held < 25
              change_silver(1)
            else
              change_silver(2)
            """) with { EnableTraining=true };
        var repo=new JsonContentLoader().LoadFromMods([TableBase,input]);
        var s=new GameSession(new GameState(),repo,host,
            config:new GameConfig{MiniGameMaxAttribute=100},capabilities:ConfigCapabilities("rules.training"));
        s.PartyService.Join("first","ally_warrior");
        var stat=s.State.Party.Members[0].GetBaseStat(StatType.Shenfa);
        s.CharacterService.AddBaseStat("first","shenfa",70-stat);
        return s;
    }

    [Theory]
    [InlineData(false,"clip",false)]
    [InlineData(true,"clip",true)]
    [InlineData(true,"wrong",false)]
    public void TrainingPolicyRequiresOwnerAndValidOptions(bool declared,string step,bool valid)
    {
        var input=GrowthInput("[]",$"# school\ntrain_growth('qinggong','hero','{step}','keep')") with{EnableTraining=declared};
        void Load()=>new JsonContentLoader().LoadFromMods([TableBase with{EnableTraining=true},input]);
        if(valid)Assert.Null(Record.Exception(Load));
        else Assert.Throws<ContentLoadException>(Load);
    }

    [Theory]
    [InlineData("train_growth('qinggong','hero','clip','keep')")]
    [InlineData("train_lightness('leader','threshold','keep','held')")]
    public void TrainingPolicyRequiresMandatoryCapabilityOnTheWritingPackage(string command)
    {
        var root = CreateTempProjectDataRoot();
        var primary = CreateContext(root, "test-base", ModType.Game);
        primary = primary with { Manifest = primary.Manifest with { Capabilities = [new("rules.training", "1.0")] } };
        var author = CreateContext(root, "courtyard", ModType.Addon);
        var input = GrowthInput("[]", "# school\n" + command) with { EnableTraining = true };
        void Load(params ModCapabilityRequest[] requests)
        {
            var writer = author with { Manifest = author.Manifest with { Capabilities = requests } };
            var loadout = new ModLoadout(primary, [writer]);
            new JsonContentLoader { StoryCommandValidator = loadout.ValidateStoryCommand }
                .LoadFromMods([TableBase, input]);
        }
        var absent = Assert.Throws<InvalidOperationException>(() => Load());
        Assert.Contains("courtyard/school", absent.Message);
        Assert.Contains("rules.training", absent.Message);
        var optional = Assert.Throws<InvalidOperationException>(
            () => Load(new ModCapabilityRequest("rules.training", "1.0", Optional: true)));
        Assert.Contains("本包必选 rules.training", optional.Message);
        Load(new ModCapabilityRequest("rules.training", "1.0"));
    }
}
