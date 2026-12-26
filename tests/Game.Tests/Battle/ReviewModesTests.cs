using Game.Application;
using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Engine;
using Game.Core.Model;
using Game.Core.Story;
using Game.StoryDsl;
using Result = Game.Core.Story.BattleOutcome;

namespace Game.Tests;

// The command IDs are part of the legacy DSL. Maps, rewards and party members are synthetic.
public sealed class ReviewModesTests
{
    private static readonly string[] Allies = ["scout", "guard", "guide", "medic"];
    private const string HuashanExit = "original_华山论剑分枝判断";

    private static InMemoryContentRepository CreateContent()
    {
        var prize = new NormalItemDefinition
        {
            Id = "token", Name = "token", Type = ItemType.Consumable, ConsumeOnUse = true,
        };
        var stages = Enumerable.Range(1, 5).Select(i => new TowerStageDefinition
        {
            Id = $"stop{i}", Index = i, BattleId = $"bridge{i}",
            Rewards = [new TowerRewardDefinition
            {
                Id = "badge", Weight = 1, MaxClaims = 1,
                Reward = new ItemRewardDefinition { ItemId = prize.Id },
            }],
        }).ToArray();
        var maps = stages.Select(s => s.BattleId).Append("试炼之地_战斗").Append("珍珑棋局_战斗");
        var exits = StoryCompiler.Compile($"""
            # 霹雳堂_胜利
            change_silver(1)
            # 霹雳堂_scout
            change_silver(2)
            # original_试炼之地.失败
            change_silver(3)
            # {HuashanExit}
            change_silver(4)
            # 珍珑棋局_胜利
            change_silver(5)
            # 珍珑棋局_失败
            change_silver(6)
            """);
        return TestContentFactory.CreateRepository(
            characters: Allies.Append(Party.HeroCharacterId).Append("rival")
                .Select(id => TestContentFactory.CreateCharacterDefinition(id)),
            items: [prize], storyScripts: [exits],
            towers: [
                new TowerDefinition { Id = "华山论剑", Name = "ridge", Stages = stages[..4] },
                new TowerDefinition { Id = "bridge", Name = "bridge", Stages = stages },
            ],
            battles: maps.Select(id => new BattleDefinition
            {
                Id = id, Name = id, Background = "battle_bg/test",
                Participants = [
                    new() { Team = 1, Facing = 1, PartyIndex = 0, Position = new GridPosition(1, 1) },
                    new() { Team = 2, CharacterId = "rival", Position = new GridPosition(2, 1) },
                ],
            }));
    }

    private sealed class Classic(string player, bool proceed, params bool[] wins) : IRuntimeHost, ISpecialBattleRuntimeHost
    {
        public GameSession Game { get; private set; } = null!;
        public readonly List<string> Maps = [];
        public readonly List<string> Picks = [];
        public readonly List<string> Lines = [];
        public int Deaths;

        public async Task<StoryCommandResult> Call(string command)
        {
            var config = new GameConfig();
            var repo = CreateContent();
            var state=new NewGameStateFactory(repo,config).Create(config.InitialPartyCharacterIds);
            Game=new GameSession(state,repo,this,config:config,randomService:new DeterministicRandomService(490));
            foreach (var key in Allies)
                Game.PartyService.Join(key,key);
            var result=await new StoryCommandDispatcher(Game,this).ExecuteCommandAsync(command,[]);
            if (result.JumpTarget is { } jump) Assert.True(repo.TryGetStorySegment(jump,out _),jump);
            Assert.Equal(wins.Length,Maps.Count);
            Assert.False(Game.BattleService.InChallenge);
            Assert.Null(state.PendingChallenge);
            Assert.Null(state.LastBattleReport);
            Assert.Null(state.CurrentReward);
            Assert.Null(state.Rewards.Keys());
            Assert.Null(Game.Profile.Rewards.Keys());
            Assert.False(Game.Payments.Pending);
            return result;
        }

        public ValueTask DialogueAsync(DialogueContext line,CancellationToken token)
        {
            Lines.Add(line.Text);
            return ValueTask.CompletedTask;
        }
        public ValueTask GameOverAsync(CancellationToken token)
        {
            Deaths++;
            return ValueTask.CompletedTask;
        }
        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice,CancellationToken token) =>
            new(Maps.Count==0 ? choice.Options.Single(x=>x.Text=="bridge").Index : proceed?0:1);
        public ValueTask<Result> ResolveBattleAsync(BattleContext battle,CancellationToken token) =>
            throw new InvalidOperationException("特殊战斗误入普通剧情入口。");
        public ValueTask<IReadOnlyList<string>> SelectCombatantsAsync(CombatantSelectionRequest request,CancellationToken token)
        {
            Assert.True(request.ForbiddenCharacterIds.SetEquals(Picks));
            var selected=Picks.Count==0 ? player : Game.State.Party.Members.First(m=>!Picks.Contains(m.Id)).Id;
            Assert.DoesNotContain(selected,request.ForbiddenCharacterIds);
            Picks.Add(selected);
            return new(new[]{selected});
        }
        public ValueTask<bool> RunBattleAsync(SpecialBattleRequest request,CancellationToken token)
        {
            Assert.Equal(Picks.Last(),Assert.Single(request.SelectedCharacterIds));
            if (request.BattleId=="珍珑棋局_战斗")
                Assert.Equal(0,Assert.IsType<ZhenlongqijuBattleRequest>(request).Level);
            else Assert.Null(Assert.IsType<OrdinaryBattleRequest>(request).Instance);
            var board=Game.BattleService.BuildBattleState(request);
            Assert.Null(board.RuleSettings.Instance);
            Assert.Null(board.Objectives);
            Assert.Null(board.Candidates);
            Assert.Null(board.ReadStatistics());
            Assert.Contains(board.Units,u=>u.Team==1);
            Assert.Contains(board.Units,u=>u.Team==2);
            Maps.Add(request.BattleId);
            return new(wins[Maps.Count-1]);
        }
    }

    [Theory]
    [InlineData("主角",true,"霹雳堂_胜利")]
    [InlineData("scout",true,"霹雳堂_scout")]
    [InlineData("scout",false,"original_试炼之地.失败")]
    public async Task Review49_Trial(string who,bool win,string exit)
    {
        var host=new Classic(who,false,win);
        Assert.Equal(exit,(await host.Call("trial")).JumpTarget);
        Assert.Equal("试炼之地_战斗",Assert.Single(host.Maps));
        Assert.Equal(win,host.Game.State.SpecialBattle.IsTrialCompleted(who));
        Assert.Equal(win?1:0,host.Game.State.SpecialBattle.TrialCompletedCharacterIds.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    public async Task Review49_Huashan(int cleared)
    {
        var host=new Classic("主角",true,cleared==4?[true,true,true,true]:cleared==0?[false]:[true,false]);
        var result=await host.Call("huashan");
        var expected=host.Game.ContentRepository.GetTower("华山论剑").Stages.OrderBy(t=>t.Index).Take(host.Maps.Count);
        Assert.Equal(expected.Select(t=>t.BattleId),host.Maps);
        Assert.Equal(host.Maps.Count,host.Picks.Distinct().Count());
        Assert.Equal(cleared==4?StoryCommandResult.Jump(HuashanExit):StoryCommandResult.End(StoryOutcome.Defeated),result);
        Assert.Equal(cleared==4?0:1,host.Deaths);
        Assert.Equal(host.Deaths,host.Game.Profile.DeathCount);
    }

    [Fact]
    public async Task T3636_ThirdLossStopsWithoutFinalBranchOrTowerReward()
    {
        var host = new Classic("主角",true,true,true,false);
        var result = await host.Call("huashan");
        var stages = host.Game.ContentRepository.GetTower("华山论剑").Stages.OrderBy(t => t.Index).Take(3);
        Assert.Equal(stages.Select(t => t.BattleId),host.Maps);
        Assert.Equal(3,host.Picks.Distinct().Count());
        Assert.Equal(StoryCommandResult.End(StoryOutcome.Defeated),result);
        Assert.Empty(host.Game.State.SpecialBattle.TowerRewardClaimCounts);
        Assert.Equal(1,host.Game.Profile.DeathCount);
    }

    [Theory]
    [InlineData("zhenlong",true)]
    [InlineData("zhenlong",false)]
    [InlineData("zhenlongqiju",true)]
    public async Task Review49_Chess(string command,bool win)
    {
        var host=new Classic("主角",false,win);
        Assert.Equal(win?"珍珑棋局_胜利":"珍珑棋局_失败",(await host.Call(command)).JumpTarget);
        Assert.Equal("珍珑棋局_战斗",Assert.Single(host.Maps));
        Assert.Equal(win?1:0,host.Game.Profile.ZhenlongqijuLevel);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public async Task Review49_Tower(int count)
    {
        var host=new Classic("主角",count!=1,
            count switch {0=>[false],1=>[true],2=>[true,false],_=>[true,true,true,true,true]});
        Assert.Equal(StoryCommandResult.None,await host.Call("tower"));
        var expected=host.Game.ContentRepository.GetTower("bridge").Stages.OrderBy(t=>t.Index).Take(host.Maps.Count);
        Assert.Equal(expected.Select(t=>t.BattleId),host.Maps);
        if (count is 0 or 2)
        {
            Assert.Empty(host.Game.State.SpecialBattle.TowerRewardClaimCounts);
            Assert.Contains(host.Game.Display.Ui("challenge.tower_loss"), host.Lines);
        }
        else
        {
            Assert.Contains(count == 1 ? host.Game.Display.Ui("challenge.leave")
                : host.Game.Display.Ui("challenge.tower_won", "bridge"), host.Lines);
            Assert.NotEmpty(host.Game.State.Inventory.Entries);
        }
    }
}
