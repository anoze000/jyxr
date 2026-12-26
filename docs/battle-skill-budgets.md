# 技能费用、次数和冷却 · rules.foundation 1.2

在 mod.json 的 capabilities 中必选 `{"id":"rules.foundation","minVersion":"1.2"}`。在 data/rule-bindings.json 的 budgets 数组中为选中的外功、子招或特技绑定规则。每个 skill 只能有一份绑定。定义包自己声明能力，不能借用主包或可选声明。1.0 的预算字段仍然有效。只在需要改变收费时机或基础费用时添加 chargeAt 或 powerCost。

## 例：同一角色两招共享两次命中

```json
{
  "budgets":[
    {"id":"wells.line","skill":"wells_stream","chargeAt":"eachHit",
     "counter":"wells.spring","limit":2,"group":"wells.school",
     "reduction":1,"categoryReduction":2,
     "powerCost":{"exponent":0.99,"scale":5.6,"multiplySize":true,"minimum":10}},
    {"id":"wells.point","skill":"wells_drop","chargeAt":"eachHit",
     "counter":"wells.spring","limit":2,"group":"wells.school",
     "powerCost":{"exponent":0.99,"scale":14.4,"minimum":10}}
  ]
}
```

定义中两招威力均为 10。「穿石」自身覆盖 2 格，单击费用 109；即使临时延长到 3 格也收 109。「滴泉」按单点计价，每次 140。两招共用两次额度。内力 350 时，穿石命中前两人后剩 132，第三人虽在范围内却已经没有可用次数。将两个 chargeAt 一起改为 hit，就只收首次命中的 109，后续目标可继续结算。

## 选择时点

|chargeAt|一次施放如何结账|适用范围|
|---|---|---|
|cast（默认）|完成施放前校验后扣一次，落空也收费。|全部可绑定技能|
|hit|首个确认命中的主击扣一次，实损为 0 也算命中。全部落空时释放。|普通伤害流程的外功、子招|
|success|首次直接生效才扣一次。零实损、满血空回、未施加的状态不算；其他直接效果仍可达标。|外功、子招、特技|
|eachHit|逐个主目标按确认命中实扣。未命中不付，下一人可用这份预留。下一击资源或次数不足即在命中判定前停止。|普通伤害流程的外功、子招|

- 所有时点都先检查一份费用。按次预留内力和怒气，预留不降低面板值，不制造可恢复的缺口，也不能被另一笔支出抢用。前置效果后重新核对来源、资源和次数。正常结束或异常均释放未用份额，保留已经提交的款项。未成功收款不会记次、启动冷却。已经施展的技能仍按一次行动、一次施放处理。
- 多目标沿用现有目标列表顺序。每击复用本次确定的单价，下一份按当时的可用资源与剩余次数判断。命中响应、追击和反击没有原招的扣款权。逐击只对主伤害判定计费。特技按其实际效果使用 success 或按施放用 cast；特技声明 hit / eachHit 装配即拒绝。
- success 看原招直接产生的实损、有效状态、恢复、怒气与行动变化等。内置特技通过实际移动、状态、回复或技能伤害回执判定；自身施放代价不计作成功。[词条分支](battle-conditions.md)的成功次数独立。
- 战斗菜单显示单价、按何时扣款以及有限次数的余额。逐击总价随实战命中数变化。越界、重复预览和取消均不扣款。无预算的原版技能维持原路径。

计时、提前补偿与主动刷新另见 [rules.foundation 1.9](battle-cooldowns.md)。

## 计价与存续

1. 不写 powerCost 时取选中招式原耗内。声明后以当前等级的威力为底，先乘幂 exponent（默认 1，有限正数），再乘 scale（必填，非负有限）；multiplySize 为 true 时再乘技能自身 ImpactSize，默认 false。向零截整后与 minimum（默认 0）取高。临时扩大、致盲缩小均不改计费尺寸。非有限值、负值和越界拒绝。倍率与下限由作者决定。
2. 将这份基础费用交给 BeforeSkillCost；再按 mpTable（另需 data.tables）取等级、基础费用 original、当前费用 current 和两者差 actual。结果须非负且不超 int 上限，向下取整。预览与实算走同一顺序。奥义替换仍按选中的来源归账，实扣怒气用结算招式。
3. limit 为正，省略则不限次。counter 省略时按选择键分别计；指定时按同一战场单位和该键共用。共享键的 limit、countFree 和 chargeAt 要一致。countFree 默认 true；false 时内力和怒气都免费才免计次，仍可进入冷却。重新授招、换主再换回、同一单位复起、清冷却均不返还用次。新建战场单位有独立次数。
4. 一次施放仅在第一笔实扣时启动冷却。新值 = 当前值 + max(0, 基础值 − reduction − categoryReduction)，加法封顶到 int 上限。基础取 baseCooldown 或技能定义。非空 group 只把同一主人、当前有效、不同招式且不同名的较短成员抬高，不从较长者反向传递。group 管冷却、counter 管次数，可分别配置。decayEvery 默认 1，按全局整轮倍数递减，0 停用。
5. BattleTrace 的 SkillPayment 记录 reserved、charged、released 或停止原因，含来源选择键、时点、目标、单价、剩余资源、次数和冷却变更。只有 charged 是已扣款。状态只在本次施放或本场单位上存在。跨场预算不在本协议内。

[规则装配](../src/Game.Content/Loading/FoundationLoader.cs) · [费用与组冷却](../src/Game.Core/Battle/SkillBudget.cs) · [扣款时点](../src/Game.Core/Battle/BattleSkillPayment.cs) · [战斗流程](battle-runtime-architecture.md) · [回归样本](../tests/Game.Tests/Battle/SkillPaymentTests.cs)
