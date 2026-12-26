# 必需保护与施放预览（rules.foundation 1.8）

使用下列字段的包需必选 `{"id":"rules.foundation","minVersion":"1.8"}`。宿主从组合声明启用本场保护，装配按定义或补丁的作者包核对。未声明时继续使用原有防败、普通状态、费用和估值路径。以下组合使用两条独立定义，数值、来源和次数均可替换。

## 受击前低于三成，保留一点生命并获得两回合保护

在天赋的 affixes 中加入：

```json
{
  "type":"hook","timing":"BeforeLethalDamage","priority":30,
  "effects":[{
    "type":"lethal_guard","id":"reed.stay","mode":"limit","origin":"Skill",
    "below":3000,"hp":1,"requiredBuff":{"buffId":"reed_ice","duration":2}
  }],
  "continuation":{"checkOnly":true,"counter":"reed.guard","limit":1}
}
```

在 buffs.json 定义相应状态：

```json
[
  {"id":"reed_ice","name":"雪幕","isDebuff":false,
   "buffRules":{"clock":"actionEnd","skipCurrentAction":true,"maxDuration":2,
                "reapply":"first","damageImmunity":["Skill","ExtraStrike"],"dispellable":true}}
]
```

1. 先结算命中、分摊和盾，再按最终承伤者当前生命、最大生命和拟扣量判断。需允许减伤，且生命为正、当前生命 × 10000 严格小于最大生命 × below、拟扣不少于生命。首项 origin 限制触发来源；damageImmunity 选择后续免疫来源。治疗不会触发。
2. requiredBuff 是持有者对自己的一次必需授予。先核对次数、支付能力、封禁及同名状态，再进入条件和概率。施加前钩子之后再核来源、目标生命与上限、状态资格和费用。授予失败不计次、不收保护费用、不占成功组，可继续下一候选。施加前其他独立规则造成的变化不回滚。必需保护若还写事件字段，施加前钩子返回后用最新值复核类型和范围；越界拒绝该项，后备可接管。没有后备时施放返回 InvalidRuleState，记录 invalidField 和字段键，关闭本次行动，已结算的独立段保留。
3. 成功时保护、费用和计次一起成立。首击按限伤扣血，再通知 OnBuffApplied；接下来的匹配伤害归零，回执仍保留原请求与 ImmunityBuffId。命中和实损是两回事，命中计费与命中位移仍可执行，吸血按实损。前段实扣为零时依赖实际损失的吸取和成功收费不会发生。
4. skipCurrentAction 仅用于 actionEnd，不能与 skipFirst 并用。本人的当前行动中途得到状态，该次结束不减时；在对方行动中取得时，下一次本人完整行动结束减一。跳过行动没有结束计时。被驱散或到期后不会退还单场额度。用不同 counter 区分独立机会，同一人物同键跨来源共享。
5. 普通行动和追击分别是 Skill、ExtraStrike；另有 Periodic、Reflection、Transfer、Share、CastCost、Counter。列表必须非空、无重复且只含有效值。只屏蔽列出的通道；示例允许施招自损、持续伤害和反击。免伤只管伤害，沉默、驱散、位移等另按对应规则。

## 必需和可选的区别

requiredBuff 只用于最终扣血前的 limit，要求 checkOnly、正数 duration、正数 level（默认 1）。状态必须是有 buffRules 和 damageImmunity 的独立正面状态，不能有额外词条，等级与时长不超上限，禁止仅续期。已有同名状态时不叠加。可配置 mpCost 或 mpPerDamage，不与补内或改怒并用。若希望“保命后再尝试加状态，失败仍保命”，沿用 [1.7 的 onSuccess](battle-defeat-rules.md) 配合 [1.6 的 apply_buff](battle-buff-rules.md)。

## 如何读取预览

在 BeginAction 成功后，传入当前单位、招式和目标格调用 BattleEngine.PreviewCast。每次从当前现场重新计算。读取 Resolved、Failure、Unavailable，只有 Resolved 为真时才用 Units、Facts、Payments 和 Cooldown。它们描述本次施放结束、成长与行动结束处理之前的战斗投影，覆盖选中招式冷却、费用、状态、生命与内力、位置、退场、效果链和实际损失。正式命令仍须重新检查现场；预览不能作为提交凭据。

|结果|含义|
|---|---|
|Failure|当前行动、来源、格子或费用不符合施放条件，可按同一命令失败原因展示。|
|random|需要随机样本才能继续，例如概率保命、格挡、随机伤害或概率附效。返回未知，不消耗实战样本。|
|RagePending|受击或攻击随机增怒未预测。只要后续不依赖该单位的实际怒气，可报告确定的生命等结果；按费用读取扣怒。|
|rage|同一单位的待定怒气影响再次加怒、设怒的实得量或后续逐击的扣怒资格，整次预览改报未知。不会为预测多抽一次样。|
|disabled、busy、window|未启用、正在结算或缺少可隔离的状态窗口。|
|legend、skill、calculator、external|可能替换为奥义、绝技或借技、专用计算器、任意处理器或永久修改等超出当前预览边界。|

[施放预览](../src/Game.Core/Battle/Engine/BattleEngine.Forecast.cs)复制场上单位、状态实例、场地来源、退场记录和有效战斗字段，在副本调用相同的施放流程。不会支付真实费用、改变状态和成长、推进真实随机源或修改共享技能冷却。组冷却传播和[击杀刷新](battle-cooldowns.md)只在副本中推演；行动结束和战果另按正式流程处理。AI 在启用 1.8 的确定分段候选中使用该投影；旧的 BattleDamageEstimator 仍为公式估值，无法确定的候选回到原估分。完整 AI 策略和界面呈现另行处理。

[伤害分段](battle-damage-stages.md) · [分摊与吸取](battle-damage-settlement.md) · [收费](battle-skill-budgets.md) · [专项验证](../tests/Game.Tests/Battle/GuardForecastTests.cs)
