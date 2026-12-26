# 战斗 Effect 与 Phase Hook 设计

本文描述当前已落地的轻量能力执行模型。它参考 GAS 的 Ability、Effect、Context、Cue 概念，
但不引入 ASC、AttributeSet 或 Tag 体系。

## 1. 执行边界

- `BattleSkillExecutor` 负责编排技能的有序步骤。
- 普通技能默认包含命中与伤害步骤；Special Skill 不进入默认伤害流程。
- Special Skill 只执行自身 Buff 和显式 Effect；混合能力通过有序 Effect 表达。
- 技能和 Hook 的显式效果经 `BattleEffectExecutor` 执行。周期效果由时间线调度并复用相关 resolver。
- 物品保持独立事务语义，只复用 Buff、恢复和资源 resolver。

所有带目标的 Effect 实现 `ITargetedBattleEffectDefinition`，由 `BattleUnitSelectorResolver` 解释
自身、来源、主目标、全体友军、全体敌军和附近友军等选择器。技能覆盖范围只决定初始目标，
具体 Effect 可以再次选择自己的作用对象。

## 2. Hook 职责

`BattleHookExecutor` 是 `BattleEngine` 公共构造参数所保留的单条 Hook 执行入口，职责拆为：

- `BattleHookRunner`：收集角色与 Buff Hook，保持稳定顺序并记录 Trace；
- `BattleHookEvaluator`：条件求值；
- `BattleHookPreviewPolicy`：拒绝随机、表现和有副作用的预览组合；
- `BattleEffectTimingPolicy`：校验 Effect 是否允许出现在当前 timing；
- `BattleEffectExecutor`：执行通过校验的 Effect。

Hook 按稳定来源顺序收集并执行。错误 timing 或不支持的 Effect 组合直接失败，不做静默兼容。

注册器冻结每个 handler 声明的合法时机，拒绝基础 `IBattleEffectContext` 与不匹配的阶段能力。
装配时由 `IBattleEffectParameterReferences.Resolve` 在当前内容仓库内解析自定义参数引用。
通用效果、专用效果和绝技共用 `BattleEffectTimingPolicy` 白名单；费用预览额外验证纯度。

## 3. 能力型 Context

公共 Hook 信息只表达 timing、所属单位、来源、目标、技能、Buff、随机服务和 execution scope。
Effect handler 通过窄接口申请能力：

- `IHitResultEffectContext`：修改命中结果；
- `IHitConfirmedEffectContext`：在命中确认后赋予状态、移动目标、扣内力或恢复来源内力；
- `IDamageCalculationEffectContext`：修改普通伤害公式；
- `IDamageApplicationEffectContext`：修改落血目标和数值；
- `IDamageTakenEffectContext`：读取实际受伤并追加反应；
- [必需保护与预览 1.8](battle-guard-forecast.md)：requiredBuff 只在最终限伤时授予，施加前重验，实际扣血后通知观察者。普通费用预览仍使用纯度检查；整招推演只在隔离副本处理允许的效果；
- [致命保护与复起 1.7](battle-defeat-rules.md)：BeforeDamageApplied 参与分摊前排序，BeforeLethalDamage 看最终待扣，BeforeDefeated 处理扣后接管和标记，AfterDefeat 只复起当前败北者。实际退场和击杀确认分开；
- `IDefeatPreventionEffectContext`：读取次数并提交一次恢复方案；详见[败北与资源](audit-battle-effects.md)；
- `IRecoveryEffectContext`：修改恢复量；
- `ISkillCostEffectContext`：修改技能消耗；
- `IBuffApplicationEffectContext`：取消或强化 Buff 应用；
- `IActionStartEffectContext`：跳过行动、调整怒气、恢复气血或扣内力。

专用 handler 只能接收声明的能力。例如真武增伤只能访问伤害计算，真武挡刀只能访问落血前
改写，怪病只能访问行动开始。内容装配和运行入口都会拒绝错误组合。

## 4. 状态变化入口

- `BattleEngine.ApplyDamage`、`BattleDamageResolver`：按伤害描述选用命中和公式，执行承伤、败北和来源侧响应；
- `BattleRecoveryResolver`：恢复量修正和实际恢复，返回请求量、修正量和实际量；
- `BattleBuffResolver`：Buff 应用、抵抗、强化与移除；[状态规则 1.6](battle-buff-rules.md) 支持精确来源、刷新策略、计时边沿和按原因响应。新规则的 `AfterBuffRound` 在减时前运行，默认 Buff 仍在减时后通知；
- `BattleResourceResolver`：怒气、行动条等资源；
- `BattleGrowthResolver`：技能、内功和角色经验及升级事实。

`BattleUnit.TakeDamage()` 等仍是最终状态原语，但规则代码不应绕过 resolver 自行拼接 timing、
实际变化量和消息。

## 5. Effect 链与保护

`BattleExecutionScope` 覆盖技能步骤、Hook、周期效果和它们产生的后续 Effect，记录序号、父
Effect、深度与规则来源。最大深度为 64；超过限制直接失败，以阻止追击、反伤等形成无限链。

## 6. 表现边界

Effect 和 Hook 只产出战斗消息，不直接依赖 Godot：

- Fact 表示已经发生的规则事实；
- Cue 请求宿主播放飘字、语音等表现；
- Trace 提供 Hook 和 Effect 链诊断。

三类消息在同一命令批次中保持相对顺序，具体播放方式由宿主决定。

## 分支后继

[分伤与资源流转](battle-damage-settlement.md) 以 route_damage、absorb_damage 或 resource_flow 作为唯一主效果。按同伴实扣、实际抵消、资源实收或上限实移判断后继。无对应响应时连同后继跳过。

[血线干预](battle-damage-stages.md) 在 BeforeDamageApplied 只以 intercept_hp 为主效果，返回 1 表示成功改写。notify_form 只允许在其成功后继中使用。跳过减伤的段不占用纯减伤规则的窗口、次数或互斥组。

声明 rules.foundation 后，可以在 Hook 增加 continuation，原 effects 只放一个主效果。主效果可以是加血、加内、加怒、加状态或移除指定状态。用目标合计实际回复、怒气改变绝对量、成功施加或移除数量对比 minimum（默认 1）。条件不成立直接跳过；主效果实得不足才走 onMiss，达到阈值走 onSuccess。主效果已发生的部分实得保留。只有成功时才触发该 Hook 的飘字、语音及互斥组占用。

```json
{"type":"hook","timing":"BeforeActionStart",
 "effects":[{"type":"add_hp","target":{"type":"self"},"value":4}],
 "continuation":{"minimum":3,"counter":"breath","limit":1,
   "onSuccess":[{"type":"add_rage","target":{"type":"self"},"value":5}],
   "onMiss":[{"type":"add_rage","target":{"type":"self"},"value":1}]}}
```

1.0 的两支合计 1–8 项，沿用白名单和时机，另允许加行动量、清除正面或负面状态。不能嵌套分支，预览不接受。可选 counter、limit 须成对出现；本场同一单位同键共享，达到上限后在条件抽样前跳过，成功后在后继之前记一次，嵌套同键不重入。BeforeDefeated 仅允许支持该时机的自定义主效果、阈值 1 和成功段；以实际接管为准，后继不能再次接管。未声明后继的旧列表仍按原顺序及停止规则执行。

[rules.foundation 1.1](battle-conditions.md) 扩展多层短路条件和定向筛选。可显式写 onZero 区分零实得，三支共用八项上限；也可只写 checkOnly=true 判定主效果，不加后继。条件未过时不进入零实得段。每条效果按执行时状态独立选人。

## 事件窗口与状态

[rules.windows 1.2](battle-effect-chains.md) 在显式 chain 内按段核当前来源，用根内访问记录、深度和节点数约束同步响应。reaction_strike 复用伤害结算，不再次执行施放命令。成功计次和提示延至后继和窗口写回完成。

见 [rules.windows 1.1](battle-event-windows.md)。在原有优先级、效果白名单和成功后继上增加显式 eventRule。先复核来源和字段，再占尝试键；普通条件后检查 unlessBuff，执行成功后读最新字段写回。OnKillConfirmed 面向击杀者，位于死亡事实与场地清理之后；OnDamageResolved 面向受击者，位于双方响应之后。两者均为可选观察和效果时机，不代替防败仲裁。
