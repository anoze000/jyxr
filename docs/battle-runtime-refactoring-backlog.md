# 战斗运行时后续议题

本文记录上游六组后续议题的处置与当前边界。现行结构见
[战斗运行时架构](battle-runtime-architecture.md)，伤害顺序见[伤害设计](battle-damage-timing-design.md)。

## 1. 间接伤害的受伤后语义（已确定）

统一由 `BattleDamageSpec` 指定来源、命中、减伤、响应。中毒至少保留 1 HP 且不引发受击响应；
施法自损、反弹、转移和分摊各自处理实际承伤及败北，不能回到承伤前阶段反复连锁。
见[伤害矩阵](battle-damage-timing-design.md#当前实现与设计边界)及[阶段三审计](audit-battle-effects.md)。

## 2. 位置变化 Effect（已核对）

过肩摔、神龙摆尾和飞向天际的强制位移经 `BattleEngine.TryRelocateByEffect` 校验落点，
`Moved` 事实附带 `EffectDestination`，宿主在技能演出中等待移动完成。现有落点和控制区规则
见[战斗流程审计](audit-battle-flow.md)。交换、传送等没有原版内容依据的机制不引入。

## 3. 死亡与特殊胜负条件

Core 当前只根据阵营存活情况输出 `Ongoing`、胜方或 `Draw`；外层暂把平局按我方失败
处理。公共扣血后的败北处理独立于受击响应开关：先允许 `BeforeDefeated` 按优先级拦截，
无人成功才触发战败 Fact、`OnDefeated` 和范围效果清理。单次恢复受阻不会扣费或耗次。
原版无独立复活、击杀触发和其他胜负条件的本次迁入需求，保留现有胜负语义。

## 4. 通用 Effect timing 白名单

`BattleEffectTimingPolicy` 已将绝技、专用 Hook 和共享效果分开列举，默认拒绝未知类型。
费用预览禁止随机、台词和副作用；恢复前不能再通过通用效果触发恢复。
自定义能力在注册时检验，加载和执行时复用同一时机策略。

## 5. 回放与诊断（保留命令批次）

命令结果已经返回有序的 Fact、Cue、Trace，`BattleState` 不保存 UI 消费队列。若后续需要
回放或长期诊断，应建立独立 `BattleHistory`，由宿主或调试设施选择性保存消息批次，不能
恢复状态与 UI 双事件源。

## 6. 仍明确不纳入

- 改变 `BattleUnit -> CharacterInstance` 的直接关联；
- 禁止战斗中即时成长或拆 `BattleUnit` 内部结构；
- 调整 `BattleEngine` 公共构造签名；
- 由 AI 直接执行真实技能或复制整套可变战斗状态（当前仅共享计划、选择器与只读估值）；
- 重做战斗物品原子性；
- 引入完整 ASC、AttributeSet 或 Tag 体系；
- 在现有职责仍内聚时继续机械拆分 `BattleBoardView`。
