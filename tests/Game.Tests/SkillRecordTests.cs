using Game.Application;
using Game.Content.Loading;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static GameSession SkillRecords(string script,bool declared=true)
    {
        var input=TableInput("[]") with { EnableSkillRecords=declared };
        WriteStory(input.ModDirectoryPath,"statistics.story",script);
        var content=new JsonContentLoader().LoadModContent([TableBase with{EnableSkillRecords=true},input]);
        return new GameSession(new GameState(),content.Repository,capabilities:ConfigCapabilities("rules.skill_records"));
    }

    private const string ChallengeGate="""
        # quota
        total = skill_records('sum',10)
        n = skill_records('count')
        allowance = 0
        if n > 200
          allowance = skill_records('ceil_mean',10) - 13
        item_cap = 10 + skill_record_bonus('art')
        quota_total = allowance
        if quota_total > global_cap - 15
          quota_total = global_cap - 15
        if quota_total > global_cap - item_cap + won
          quota_total = global_cap - item_cap + won
        if quota_total < 0
          quota_total = 0
        menu_open = allowance != 0
        selectable = menu_open and unlocked and quota_total > won
        """;

    [Theory]
    [InlineData(0,0,20,10,0,0,0)]
    [InlineData(200,4000,20,10,0,0,0)]
    [InlineData(201,2613,20,10,0,0,0)]
    [InlineData(201,2412,20,10,0,-1,0)]
    [InlineData(201,2614,20,10,0,1,1)]
    [InlineData(201,4020,15,10,0,7,0)]
    [InlineData(201,4020,20,19,1,7,2)]
    [InlineData(201,4020,20,20,1,7,1)]
    public async Task T2333_To_T2338_ProfileRecordsUseExactCeilingAndOriginalKeys(
        int count,int sum,int cap,int current,int won,int allowance,int limit)
    {
        var s=SkillRecords(ChallengeGate);
        var profile=s.Profile;
        var slot=s.SaveGameService.CreateSave();
        var values=new Dictionary<string,int>();
        if (current>10) values["art"]=current-10;
        int remainder=sum-count*10-values.Values.Sum();
        for (int i=count-values.Count;i>0;i--)
        {
            int amount=remainder/i;
            values.Add("item"+i,amount);
            remainder-=amount;
        }
        profile.SetSkillMaxLevelBonuses(values);
        s.SaveGameService.LoadSave(slot);
        var story=s.State.Story;
        story.SetVariable("global_cap",ExpressionValue.FromNumber(cap));
        story.SetVariable("won",ExpressionValue.FromNumber(won));
        ExpressionValue Read(string name)
        {
            Assert.True(story.TryGetVariable(name,out var value),name);
            return value;
        }
        foreach (bool unlocked in new[]{true,false,true})
        {
            story.SetVariable("unlocked",ExpressionValue.FromBoolean(unlocked));
            await s.StoryService.ExecuteAsync("quota");
            Assert.Equal(count,Read("n").Number);
            Assert.Equal(sum,Read("total").Number);
            Assert.Equal(current,Read("item_cap").Number);
            Assert.Equal(allowance,Read("allowance").Number);
            Assert.Equal(limit,Read("quota_total").Number);
            Assert.Equal(allowance!=0,Read("menu_open").Boolean);
            Assert.Equal(unlocked && limit>won,Read("selectable").Boolean);
            Assert.Equal(values.OrderBy(p=>p.Key),s.Profile.SkillMaxLevelBonuses.OrderBy(p=>p.Key));
        }
        var other=SkillRecords(ChallengeGate);
        Assert.Empty(other.Profile.SkillMaxLevelBonuses);
    }

    [Theory]
    [InlineData("skill_records('sum',10)",false)]
    [InlineData("skill_records('ceil_mean',2.5)",true)]
    [InlineData("skill_records('missing')",true)]
    [InlineData("skill_record_bonus('')",true)]
    [InlineData("skill_record_bonus('fireball')",false)]
    public void ProfileQueriesRequireDeclaredAndValidReads(string code,bool declared)
    {
        var error=Assert.Throws<ContentLoadException>(()=>SkillRecords("# quota\nvalue = "+code,declared));
        Assert.Contains("rules.skill_records",error.Message);
    }
}
