using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;
using Game.Core.Story;
using Game.Expressions;
using BattleOutcome = Game.Core.Story.BattleOutcome;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string PrizeRoute = """{"count":2,"stages":[{"entries":["five"]}]}""";
    private const string PrizeList = """
        {"limit":2,"grants":[{"kind":"silver","amount":7},{"kind":"experience","amount":4},
         {"kind":"item","id":"healing_potion","amount":2,"first":true},{"kind":"unlock","id":"yard.star","first":true},
         {"kind":"drop","pool":[{"weight":1},{"item":"healing_potion","weight":2}]}]}
        """;
    private const string PrizeCap = """{"grants":[{"kind":"skillCap","id":"fireball","amount":2}]}""";

    private static ModContentInput PrizePack(string rewards, string? script = null,
        string route = PrizeRoute, bool stats = false)
    {
        var pack = LadderPack(route,script,statistics:stats) with
            {EnableCarry=true, EnableRewards=true, EnableStatistics=stats};
        var path = Path.Combine(pack.DataDirectoryPath,"battle-modes.json");
        File.WriteAllText(path,File.ReadAllText(path)
            .Replace("\"option\":\"sixth\"","\"option\":\"sixth\",\"rewards\":"+rewards)
            .Replace("\"option\":\"fifth\"","\"option\":\"fifth\",\"rewards\":{\"grants\":[{\"kind\":\"silver\",\"amount\":51}]}"));
        return pack;
    }

    private static GameSession PrizeSession(TrekHost host, string policy=PrizeList, string route=PrizeRoute,
        string script=LadderStory, IRandomService? rng=null, bool stats=false, bool mastery=false,
        IRuntimeHost? external=null, int initialScore=0, string? constants=null, bool history=false)
    {
        var pack = PrizePack(policy,script,route,stats);
        if (constants != null)
        {
            pack = pack with { EnableConstants=true };
            File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "constants.json"), constants);
        }
        var content = new JsonContentLoader().LoadFromMods(mastery ? [TableBase,LessonInput(),pack] : [TableBase,pack]);
        var game = CreateContext(CreateTempProjectDataRoot(),"yard",ModType.Game);
        var manifest = game.Manifest with
        {
            Capabilities = [new("battle.modes","1.11"),new("story.flow","1.0"),new("state.scoped","1.0"),
                new("rules.windows","1.1")],
            States = [new("score","battle","int",JsonSerializer.SerializeToElement(initialScore),"rule"),
                new("total","challenge","int",JsonSerializer.SerializeToElement(0),"rule")]
        };
        if (constants != null)
            manifest = manifest with { Capabilities = [..manifest.Capabilities!, new("data.constants","1.0")] };
        if (history)
            manifest = manifest with { Capabilities = [..manifest.Capabilities!, new("ui.reading-history","1.0")] };
        var caps = new ModLoadout(game with {Manifest=manifest},[]).Capabilities;
        var s = host.Session = new GameSession(new GameState(),content,external ?? host,config:new GameConfig
        {
            EnemyRandomTalentIds=[], EnemyRandomTalentCrazy1Ids=[], EnemyRandomTalentCrazy2Ids=[],
            EnemyRandomTalentCrazy3Ids=[], OrdinaryBattleDropChance=0, BattleGoldDropChance=0
        },randomService:rng ?? new LadderRandom(),capabilities:caps);
        s.PartyService.Join("a","ally_warrior");
        s.PartyService.Join("b","ally_mage");
        return s;
    }

    [Theory]
    [InlineData("win",2)]
    [InlineData("gain",1)]
    public async Task Rewards_T3694SixthStillWinsAtCap(string count,int claims)
    {
        var host = new TrekHost();
        var script = LadderStory.Replace("change_silver(100)", """
            wins = battle_wins('six')
              uses = battle_claims('six')
              delta = battle_granted('six','skillCap','fireball')
              change_silver(100)
            """);
        var s = PrizeSession(host,PrizeCap.Replace("\"grants\"", "\"count\":\""+count+"\",\"grants\""),script:script);
        await FinishLadder(s);
        Assert.Equal(2,s.Profile.GetSkillMaxLevelBonus("fireball"));
        host.OnBoard = board =>
        {
            if (board.RuleSettings.Instance!.Stage == 1) s.Profile.AddSkillMaxLevelBonus("fireball",8);
            Assert.Equal(0,s.ModState.Read("yard:score").Number);
            s.ModState.SetRule("yard:score",ExpressionValue.FromNumber(6));
        };
        var end = await FinishLadder(s);
        Assert.Equal(BattleOutcome.Win,end.Outcome);
        Assert.Equal(202,s.State.Currency.Silver);
        Assert.Equal(10,s.Profile.GetSkillMaxLevelBonus("fireball"));
        var receipt = s.State.CurrentReward!;
        Assert.Equal(end.Settlement,receipt.Reference);
        Assert.Equal(("sixth","five"),(receipt.Reference.OptionId,receipt.Reference.SourceEntryId));
        Assert.False(receipt.First);
        Assert.Equal(new RewardLine("skillCap","fireball",2,0,"cap"),Assert.Single(receipt.Lines));
        Assert.Contains("实得 0",host.Notices.Last());
        Assert.Equal(2,s.State.Story.Variables["wins"].Number);
        Assert.Equal(claims,s.State.Story.Variables["uses"].Number);
        Assert.Equal(0,s.State.Story.Variables["delta"].Number);
        Assert.Equal(0,s.BattleRewards.Preview("five").Wins);
        Assert.Throws<InvalidOperationException>(()=>s.ModState.Read("yard:score"));
    }

    [Fact]
    public async Task Rewards_FirstLimitDrawsLookupAndReplayHaveIndependentEffects()
    {
        var rng = new LadderRandom();
        var host = new TrekHost();
        var s = PrizeSession(host,rng:rng);
        int xp = s.State.Party.GetMember("a").Experience;
        int commits = 0;
        s.Payments.BindPersistence((save,p) =>
        {
            commits++;
            Assert.Equal(commits,save.Rewards!.Count);
            Assert.Equal(commits,p.Rewards!.Count);
            Assert.Null(p.Payments);
            Assert.Null(save.Payments);
        });
        host.OnBoard = board =>
        {
            var request = new OrdinaryBattleRequest("yard_map",["a"]) {Instance=board.RuleSettings.Instance};
            Assert.Throws<InvalidOperationException>(()=>s.BattleService.PreviewVictorySettlement(board,request));
            Assert.Equal(commits,rng.Draws);
        };
        Assert.Equal(5,s.BattleRewards.Preview("six").Expected.Length);
        Assert.Equal(5,s.BattleRewards.Preview("six").Expected.Length);
        Assert.Equal(0,rng.Draws);
        var key = (await FinishLadder(s)).Settlement!;
        var row = s.BattleRewards.Find(key)!;
        Assert.Equal((true,true,5),(row.First,row.Counted,row.Lines.Length));
        Assert.Equal(xp+4,s.State.Party.GetMember("a").Experience);
        Assert.Equal(108,s.State.Currency.Silver);
        Assert.True(s.Profile.IsAchievementUnlocked("yard.star"));
        Assert.True(s.State.Inventory.ContainsStack(s.ContentRepository.GetItem("healing_potion"),3));
        Assert.Same(row,s.BattleRewards.Find(key));
        Assert.Null(s.BattleRewards.Find(key with { OptionId="fifth" }));
        Assert.Null(s.BattleRewards.Find(key with { Stage=1 }));
        Assert.Equal(s.BattleRewards.Describe(row),s.BattleRewards.Describe(s.BattleRewards.Find(key)!));
        Assert.Equal(1,rng.Draws);
        Assert.Equal(3,s.BattleRewards.Preview("six").Expected.Length);
        await FinishLadder(s);
        Assert.Empty(s.BattleRewards.Preview("six").Expected);
        await FinishLadder(s);
        Assert.Equal(3,commits);
        Assert.Equal(2,rng.Draws);
        Assert.Equal(317,s.State.Currency.Silver);
        Assert.Equal(xp+8,s.State.Party.GetMember("a").Experience);
        Assert.True(s.State.CurrentReward!.Limited);
        Assert.False(s.State.CurrentReward.Counted);
        Assert.Equal(3,s.BattleRewards.Preview("six").Wins);
        Assert.Equal(2,s.BattleRewards.Preview("six").Claims);
        Assert.Equal(3,host.Notices.Count);
        Assert.Contains("上限",host.Notices.Last());
    }

    [Fact]
    public async Task Rewards_SingleFieldUsesItsOwnPolicyAndNoSeriesPrize()
    {
        var s = PrizeSession(new(), script: SingleBattleStory("five"));
        await FinishLadder(s);
        Assert.Equal(152,s.State.Currency.Silver);
        Assert.Equal("fifth",s.State.CurrentReward!.Reference.OptionId);
        Assert.Equal(1,s.BattleRewards.Preview("five").Wins);
        Assert.Equal(0,s.BattleRewards.Preview("six").Wins);
    }

    [Theory]
    [InlineData(BattleOutcome.Lose)]
    [InlineData(BattleOutcome.Timeout)]
    [InlineData(BattleOutcome.Draw)]
    [InlineData(BattleOutcome.Surrender)]
    public async Task Rewards_IntermediateDefeatLeavesNoDrawOrPrize(BattleOutcome stop)
    {
        var host = new TrekHost();
        host.Answers.Enqueue(BattleOutcome.Win);
        host.Answers.Enqueue(stop);
        var rng = new LadderRandom();
        var s = PrizeSession(host,route:PrizeRoute.Replace(":2",":3"),rng:rng);
        s.Payments.BindPersistence((_,_)=>throw new InvalidOperationException());
        Assert.Equal(stop,(await FinishLadder(s)).Outcome);
        Assert.Equal(2,host.Openings.Count);
        Assert.Null(s.State.CurrentReward);
        Assert.Null(s.Profile.Rewards.Snapshot());
        Assert.Empty(s.State.Inventory.Entries);
        Assert.Empty(host.Notices);
        Assert.Equal(0,rng.Draws);
        Assert.Equal(11,s.State.Currency.Silver);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Rewards_PauseResumeOrAbandon(int decision)
    {
        var host = new TrekHost(2,decision);
        var rng = new LadderRandom();
        var s = PrizeSession(host,route:PrizeRoute.Replace("\"count\"", "\"carry\":{\"pauseAfter\":[1]},\"count\""),rng:rng);
        var pause = await PauseTrek(s);
        Assert.Equal(0,rng.Draws);
        Assert.Null(pause.Rewards);
        s.SaveGameService.LoadSave(pause);
        var end = await FinishLadder(s);
        if (decision==1)
        {
            Assert.Equal(BattleOutcome.Cancel,end.Outcome);
            Assert.Equal(0,rng.Draws);
            Assert.Null(s.State.CurrentReward);
            return;
        }
        var receipt = s.State.CurrentReward!;
        Assert.Equal(pause.Challenge!.ChallengeId,receipt.Reference.ChallengeId);
        var save = s.SaveGameService.CreateSave();
        Assert.Throws<InvalidDataException>(()=>s.SaveGameService.LoadSave(pause));
        Assert.Same(receipt,s.State.CurrentReward);
        s.SaveGameService.LoadSave(save);
        s.SaveGameService.LoadSave(save);
        Assert.Equal(receipt,s.BattleRewards.Find(end.Settlement!));
        Assert.Equal(1,rng.Draws);
        Assert.Equal(108,s.State.Currency.Silver);
        Assert.Single(s.State.Rewards.Keys()!);
    }

    [Theory]
    [InlineData("save",0,1)]
    [InlineData("profile",1,1)]
    [InlineData("round",0,0)]
    public async Task Rewards_ScopeControlsCounterButNeverReusesAnId(string scope,int previous,int next)
    {
        var s=PrizeSession(new(),PrizeList.Replace("\"limit\":2","\"limit\":1,\"scope\":\""+scope+"\""));
        var start=s.SaveGameService.CreateSave();
        var key=(await FinishLadder(s)).Settlement!;
        var won=s.SaveGameService.CreateSave();
        s.SaveGameService.LoadSave(start);
        Assert.Equal(previous,s.BattleRewards.Preview("six").Wins);
        Assert.NotNull(s.BattleRewards.Find(key));
        s.SaveGameService.LoadSave(won);
        s.State.Adventure.SetRound(2);
        Assert.Equal(next,s.BattleRewards.Preview("six").Claims);
    }

    [Theory]
    [InlineData(false,1)]
    [InlineData(true,0)]
    public async Task Rewards_EffectiveCapUsesRoundOrFixedCurve(bool mastery,int expected)
    {
        var s=PrizeSession(new(),PrizeCap,mastery:mastery);
        s.State.Adventure.SetRound(2);
        s.Profile.AddSkillMaxLevelBonus("fireball",8);
        await FinishLadder(s);
        Assert.Equal(expected,s.State.CurrentReward!.Lines[0].Actual);
        Assert.Equal(8+expected,s.Profile.GetSkillMaxLevelBonus("fireball"));
    }

    [Fact]
    public async Task Rewards_ContributionUsesActualMemberNotLeader()
    {
        var host=new TrekHost {Member="b"};
        var s=PrizeSession(host,"""{"show":false,"grants":[{"kind":"experience","id":"best","amount":3}]}""",stats:true);
        var member=s.State.Party.GetMember("b");
        int before=member.Experience;
        await FinishLadder(s);
        Assert.Equal("b",s.State.LastBattleReport!.Rank().Best!.Participant.Character);
        Assert.Equal(before+3,member.Experience);
        Assert.Equal(new RewardLine("experience","b",3,3,"granted"),Assert.Single(s.State.CurrentReward!.Lines));
        Assert.Empty(host.Notices);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rewards_FailedStoryOrStoreRestoresAllGrants(bool write)
    {
        var script=write?LadderStory:LadderStory.Replace("change_silver(100)","change_silver(-200)");
        var policy=PrizeList.Replace("\"grants\":[","\"grants\":[{\"kind\":\"skillCap\",\"id\":\"fireball\"},");
        var s=PrizeSession(new(),policy,script:script);
        int before=s.State.Party.GetMember("a").Experience;
        bool saving=false;
        s.Payments.BindPersistence((save,profile)=>
        {
            saving=true;
            Assert.Single(save.Rewards!);
            Assert.Single(profile.Rewards!);
            throw new IOException("disk");
        });
        await Assert.ThrowsAnyAsync<Exception>(()=>s.StoryService.ExecuteAsync("climb"));
        Assert.Equal(write,saving);
        Assert.Equal(before,s.State.Party.GetMember("a").Experience);
        Assert.False(s.Profile.IsAchievementUnlocked("yard.star"));
        Assert.Equal(0,s.Profile.GetSkillMaxLevelBonus("fireball"));
        Assert.Null(s.Profile.Rewards.Snapshot());
        Assert.Null(s.State.Rewards.Keys());
        Assert.False(s.Payments.Pending);
        Assert.Equal(0,s.State.Currency.Silver);
        Assert.Empty(s.State.Inventory.Entries);
    }

    [Fact]
    public async Task Rewards_InterruptedJointWriteReplaysWithoutRollingAgain()
    {
        var paths=new ModStoragePaths(CreateTempProjectDataRoot().Path,"yard");
        var rng=new LadderRandom();
        var s=PrizeSession(new(),rng:rng);
        var stale=GameProfileRecord.Create(s.Profile);
        Directory.CreateDirectory(paths.ProfilePath);
        s.Payments.BindPersistence((save,p)=>PaymentJournal.Write(paths,
            JsonSerializer.Serialize(new {SaveGame=save},GameJson.Default),p));
        var key=(await FinishLadder(s)).Settlement!;
        Assert.True(File.Exists(paths.ProfilePath+".payment"));
        Directory.Delete(paths.ProfilePath);
        PaymentJournal.Recover(paths);
        PaymentJournal.Recover(paths);
        Assert.False(File.Exists(paths.ProfilePath+".payment"));
        var profile=JsonSerializer.Deserialize<GameProfileRecord>(File.ReadAllText(paths.ProfilePath),GameJson.Default)!;
        var fresh=PrizeSession(new(),rng:rng);
        fresh.ReplaceProfile(profile.Restore());
        using var doc=JsonDocument.Parse(File.ReadAllText(paths.AutoSavePath));
        var save=doc.RootElement.GetProperty("SaveGame").Deserialize<SaveGame>(GameJson.Default)!;
        fresh.SaveGameService.LoadSave(save);
        Assert.True(fresh.Profile.IsAchievementUnlocked("yard.star"));
        Assert.Equal(108,fresh.State.Currency.Silver);
        Assert.Equal(s.BattleRewards.Find(key)!.Lines.ToArray(),fresh.BattleRewards.Find(key)!.Lines.ToArray());
        Assert.Throws<InvalidDataException>(()=>PaymentJournal.CheckPriorReceipts(paths.ProfilePath,stale));
        Assert.Throws<InvalidDataException>(()=>fresh.ReplaceProfile(stale.Restore()));
        Assert.Throws<InvalidDataException>(()=>fresh.SaveGameService.LoadSave(save with {Rewards=[Guid.NewGuid()]}));
        Assert.Throws<InvalidDataException>(()=>fresh.SaveGameService.LoadSave(save with {Rewards=[key.ChallengeId,key.ChallengeId]}));
        Assert.Throws<InvalidDataException>(()=>PaymentJournal.Write(paths,File.ReadAllText(paths.AutoSavePath),stale));
        Assert.Equal(1,rng.Draws);
    }

    [Fact]
    public async Task Rewards_PlainEntryHasNoLedgerOrExtraRandomCalls()
    {
        var rng=new LadderRandom();
        var s=TrekSession(new(),series:PrizeRoute,random:rng);
        await FinishLadder(s);
        Assert.Equal(0,rng.Draws);
        Assert.Equal(101,s.State.Currency.Silver);
        Assert.DoesNotContain("\"Rewards\"",JsonSerializer.Serialize(s.SaveGameService.CreateSave(),GameJson.Default));
        Assert.DoesNotContain("\"Rewards\"",JsonSerializer.Serialize(GameProfileRecord.Create(s.Profile),GameJson.Default));
    }

    [Theory]
    [InlineData("""{"scope":"battle","grants":[]}""")]
    [InlineData("""{"count":"auto","grants":[]}""")]
    [InlineData("""{"limit":0,"grants":[]}""")]
    [InlineData("""{"grants":[null]}""")]
    [InlineData("""{"grants":[{"kind":"silver","amount":0}]}""")]
    [InlineData("""{"grants":[{"kind":"skillCap","id":"absent"}]}""")]
    [InlineData("""{"grants":[{"kind":"item","id":"absent"}]}""")]
    [InlineData("""{"grants":[{"kind":"experience","id":"best"}]}""")]
    [InlineData("""{"grants":[{"kind":"unlock","id":"a","amount":2}]}""")]
    [InlineData("""{"grants":[{"kind":"drop","pool":[]}]}""")]
    [InlineData("""{"grants":[{"kind":"drop","pool":[{"weight":0}]}]}""")]
    [InlineData("""{"grants":[{"kind":"drop","pool":[{"weight":2147483647},{"weight":1}]}]}""")]
    [InlineData("""{"grants":[{"kind":"drop","pool":[{"weight":1,"item":"missing"}]}]}""")]
    [InlineData("""{"grants":[{"kind":"callback"}]}""")]
    public void Rewards_MalformedPolicyFailsAtLoad(string policy)
    {
        Assert.Throws<ContentLoadException>(()=>new JsonContentLoader().LoadFromMods([TableBase,PrizePack(policy)]));
    }

    private sealed class DelayedRewardHost(TrekHost inner, bool delayReceipt) : IRuntimeHost
    {
        internal readonly TaskCompletionSource<BattleOutcome> Battle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Dialogue = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice,CancellationToken token) =>
            inner.ChooseOptionAsync(choice,token);
        public ValueTask DialogueAsync(DialogueContext line,CancellationToken token) => new(Dialogue.Task);
        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext context,CancellationToken token)
        {
            var result=inner.ResolveBattleAsync(context,token);
            return delayReceipt ? result : new(Battle.Task);
        }
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public async Task Rewards_CancelOrReplaceBeforeLateReply(bool receipt,bool replace)
    {
        var host=new TrekHost();
        var delayed=new DelayedRewardHost(host,receipt);
        var s=PrizeSession(host,external:delayed);
        var prior=s.SaveGameService.CreateSave();
        int writes=0;
        s.Payments.BindPersistence((_,_)=>writes++);
        var task=s.StoryService.ExecuteAsync("climb");
        var ticket=Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        Assert.Equal(receipt?"battle_reward":"battle",ticket.Owner);
        Assert.Equal(receipt,s.Payments.Pending);
        if (replace)
        {
            s.SaveGameService.LoadSave(prior);
            Assert.Equal(StoryOutcome.StateReplaced,await task.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        else
        {
            Assert.True(s.Execution.CancelRequest(ticket));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>task.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        delayed.Battle.SetResult(BattleOutcome.Win);
        delayed.Dialogue.SetResult();
        Assert.False(s.Execution.CancelRequest(ticket));
        Assert.Null(s.State.Rewards.Keys());
        Assert.Null(s.Profile.Rewards.Keys());
        Assert.False(s.Payments.Pending);
        Assert.False(s.Profile.IsAchievementUnlocked("yard.star"));
        Assert.Equal(0,s.State.Currency.Silver);
        Assert.Equal(0,writes);
    }

    [Theory]
    [InlineData(0,3)]
    [InlineData(1,2)]
    public async Task Rewards_RetryOrLeaveAfterWin(int choice,int stages)
    {
        var host=new TrekHost(0,choice);
        host.Answers.Enqueue(BattleOutcome.Lose);
        var rng=new LadderRandom();
        var s=PrizeSession(host,route:"""{"count":2,"retries":1,"confirm":true,"stages":[{"entries":["five"],"lose":"retry"}]}""",rng:rng);
        var end=await FinishLadder(s);
        Assert.Equal(stages,host.Openings.Count);
        Assert.Equal(1-choice,rng.Draws);
        Assert.Equal(1-choice,s.BattleRewards.Preview("six").Wins);
        if (choice==0) Assert.Equal(stages,s.BattleRewards.Find(end.Settlement!)!.Reference.Stage);
        else Assert.Null(s.State.CurrentReward);
    }

    [Fact]
    public async Task Rewards_EmptyDrawAndDuplicateUnlockDoNotConsumeGainQuota()
    {
        var rng=new LadderRandom();
        var s=PrizeSession(new(),"""
            {"count":"gain","limit":1,"grants":[{"kind":"drop","pool":[{"weight":3}]},
             {"kind":"unlock","id":"yard.star"}]}
            """,rng:rng);
        s.Profile.UnlockAchievement("yard.star");
        await FinishLadder(s);
        var receipt=s.State.CurrentReward!;
        Assert.Equal(new[]{"empty","unlocked"},receipt.Lines.Select(x=>x.Reason));
        Assert.All(receipt.Lines,x=>Assert.Equal(0,x.Actual));
        Assert.False(receipt.Counted);
        Assert.False(s.BattleRewards.Preview("six").Limited);
        Assert.Equal(1,rng.Draws);
    }

    [Fact]
    public async Task Rewards_MultipleWinsInOneStoryCommitTogether()
    {
        var rng=new LadderRandom();
        var s=PrizeSession(new(),script:LadderStory+"\n"+LadderStory.Split('\n',2)[1],rng:rng);
        int writes=0;
        s.Payments.BindPersistence((save,p)=>
        {
            writes++;
            Assert.Equal(2,p.Rewards!.Count);
            Assert.Equal(2,save.Rewards!.Distinct().Count());
        });
        await s.StoryService.ExecuteAsync("climb");
        Assert.Equal(2,rng.Draws);
        Assert.Equal(1,writes);
        Assert.Equal(216,s.State.Currency.Silver);
        Assert.Equal(new[]{true,false},s.Profile.Rewards.Snapshot()!.Select(x=>x.First));
    }

    [Fact]
    public void Rewards_AuthorAndStoryMustBothOptIn()
    {
        var loader=new JsonContentLoader();
        var pack=PrizePack(PrizeList);
        Assert.Contains("1.11",Assert.Throws<ContentLoadException>(()=>
            loader.LoadFromMods([TableBase,pack with {EnableRewards=false}])).Message);
        var dir=CreateSparseAddonDirectory();
        WriteStory(dir,"caller.story",LadderStory);
        var caller=new ModContentInput("other",dir,false)
            {EnableBattleModes=true,EnableDeployment=true,EnableCarry=true,EnableSeries=true,EnableStoryFlow=true};
        Assert.Contains("1.11",Assert.Throws<InvalidOperationException>(()=>
            loader.LoadFromMods([TableBase,pack,caller])).Message);
    }
}
