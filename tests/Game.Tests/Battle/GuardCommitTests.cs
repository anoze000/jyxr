using Game.Core.Affix;
using Game.Core.Battle;
using Game.Expressions;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidRequiredGuardWriteIsRejectedBeforePaymentAndCanYieldToFallback(bool fallback)
    {
        var session = EventSession();
        using var window = session.ModState.Enter("battle");
        session.ModState.SetRule("bell:battle", ExpressionValue.FromNumber(int.MaxValue));
        var guard = ReedGuard() with
        {
            WindowKey = "alarm", EventRule = new(Write: Field("battle", "add", 1))
        };
        var lesser = SaveLife(new LethalGuardEffect("backup", "limit", Hp: 2),
            1, "backup", HookTiming.BeforeLethalDamage);
        var target = LifeTarget(29, 20, fallback ? [guard, lesser] : [guard]);
        var source = StageCaster([Direct(29)], Fee(SkillChargePoint.Success));
        var state = ReedField(source, target);
        var engine = EventEngine(session);
        var skill = Ready(engine, state);
        var forecast = engine.PreviewCast(state, source.Id, skill, target.Position);
        var cast = engine.CastSkill(state, source.Id, skill, target.Position);
        Assert.Equal(fallback, cast.Success);
        Assert.Equal(fallback, forecast.Resolved);
        Assert.Equal(fallback ? 2 : 29, target.Hp);
        Assert.Equal(fallback ? 37 : 40, source.Mp);
        Assert.Equal(20, target.Mp);
        Assert.Equal(0, target.GetAbilityUsageCount(GuardKey));
        Assert.False(target.HasBuff("reed"));
        Assert.Null(state.CurrentAction);
        Assert.Null(state.CurrentExecutionScope);
        Assert.Equal(int.MaxValue, session.ModState.Read("bell:battle").Number);
        if (fallback)
        {
            Assert.Equal(1, target.GetAbilityUsageCount("hook:success:backup"));
            return;
        }
        Assert.Equal(BattleCommandFailureReason.InvalidRuleState, cast.Failure!.Reason);
        Assert.Equal(cast.Failure.Reason, forecast.Failure);
        Assert.False(engine.CastSkill(state, source.Id, skill, target.Position).Success);
        session.ModState.SetRule("bell:battle", ExpressionValue.FromNumber(0));
        Ready(engine, state);
        Assert.True(engine.CastSkill(state, source.Id, skill, target.Position).Success);
        Assert.Equal((1, 15, 37, 1), (target.Hp, target.Mp, source.Mp, target.GetAbilityUsageCount(GuardKey)));
        Assert.Equal(1, session.ModState.Read("bell:battle").Number);
    }
}
