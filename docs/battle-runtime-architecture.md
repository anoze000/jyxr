# 战斗运行时架构

## 施放与响应来源

施放时记录所选来源和实际招式。显式[效果链](battle-effect-chains.md)用战场内的根、规则节点、效果序号和父击次连接决策与事实。施放来源、当前规则持有者、提供者与实际承伤者分别记录。子规则同步返回，异常路径也恢复父作用域；访问表在根结束后释放。预览不进入效果链。

## 分层方向

依赖固定为：

```text
Game.Godot battle host
    ├── Game.Application battle use cases ──→ Game.Core battle runtime
    └── Game.Presentation battle UI flow  ──→ Game.Core battle runtime
```

Core 不依赖 Application、Presentation 或 Godot。Application 负责根据 request 建立战斗、结算和 carryover；
Presentation 负责与 UI 引擎无关的交互状态和展示流程；Godot 负责输入、控件、资源和演出适配。

## Core

`BattleEngine` 保留命令入口和战斗时间线，具体职责下沉到：

- `BattleSkillExecutor`：技能计划；
- `BattleEffectExecutor`：统一 Effect 执行；
- 各状态 resolver：伤害、恢复、Buff、资源与成长；
- `BattleHookRunner`：角色与 Buff Hook 的收集、稳定顺序和 Trace；
- `BattleOutcomeEvaluator`：阵营存活结果；
- `BattleUnitSelectorResolver` / `BattleSkillTargeting`：Effect 与技能空间目标；
- `BattleExecutionScope`：Effect 链顺序和递归保护。

`BattleUnit` 继续直接引用 `CharacterInstance`，战斗成长立即写入角色实例。

`BattleEngine` 可注入 `IBattleDamageCalculator` 和 `ILegendSkillResolver`。未指定时分别使用 `BattleDamageCalculator` 和 `LegendSkillResolver`。

[rules.foundation 1.8 必需保护与预览](battle-guard-forecast.md) 在最终限伤时共同提交保护与次数。确定性招式在独立战场副本复用施放路径，隔离命令、状态和费用，随机分支返回未知。公式估值仍用于不确定候选。

[rules.foundation 1.7 致命保护、阵亡与复起](battle-defeat-rules.md) 区分分摊前限伤、最终扣前保护、扣后接管、实际退场与返场。执行命令期间延后胜负判断，退场先清来源，再给本人复起机会，最后确认敌对击杀。返场更换生命代次，保留本场次数。

[rules.foundation 1.6 状态叠加与寿命](battle-buff-rules.md) 按持有者和可选施加者合并，分开结算等级、余时及计时进度。新规则在周期效果之后才减时，撤销按实例发事实。

[rules.foundation 1.5 实扣与流转](battle-damage-settlement.md) 在扣前分伤、转移和抵伤，在来源响应按选定基数结算回复、上限、实收和溢出。二次分伤走原扣血和败北入口，不重复提交主击费用。

[rules.foundation 1.4 分段伤害](battle-damage-stages.md) 只在绑定普通招式时按目标展开段序，复用既有命中、计算、扣前与实扣路径。快照只在声明段更新，费用、位置和来源逐段重验。未绑定时仍按下述单击路径结算。

[rules.foundation 1.3 空间规则](battle-space.md) 为普通招式提供格序、阵营、遮挡、选择时机和命中位移。范围物品区分可投中心与受用名单，按行动复核后一次提交背包。取消移动前重新检查起点。未绑定空间规则时沿用以下招式流程。

技能施放、棋盘预览与 AI 共用几何定义。初始目标由 `CanImpactSelf`、友伤和阵营规则筛选；
效果再用选择器解析自己的目标。主动回怒读取执行计划累积的实际敌方目标，整次只判定一次。
`BattleAiEvaluationContext` 的位置索引只在单次决策内使用，候选流式择优，预览不提交规则变更。
[AI 候选规则](battle-candidates.md)显式启用时，按移动后的占位和面向检查技能与物品。候选快照只保存在本次行动，包含来源、中心占位、对象及生命代次、药堆版本；到位后按相同规则重算。手动与自动共用 ItemUseService；包内物品清单和出战身份仅限制自动用物。
[AI 行为策略](battle-strategy.md)按当前场次、行动者与阶段选择第一条命中规则。预排只调整普通攻击搜索，技能与物品沿用既有估值器收集各对象的贡献，移动、守点和近身风险按本次决策的落点缓存。行动计划附带分项估值，策略行动到位后重新选择，提交前再验证来源、资格与评分。
用药的面板准入、棋盘高亮和最终校验都通过 `BattleItemTargeting`。具体配置、决策基准和
已知估值边界见[战斗决策、施法与宿主交互](audit-battle-flow.md)。

## 命令与消息

所有改变状态的引擎命令返回 `BattleCommandResult<T>`：

- `Success` 和失败信息；
- 命令业务结果；
- 本次命令产生的单一有序 `BattleMessage` 列表。

消息分为：

- `BattleFact`：伤害、恢复、移动、Buff、成长等已发生事实；
- `BattleCue`：飘字、语音等宿主表现请求；
- `BattleTrace`：Hook 触发与 execution scope 诊断。

`BattleState` 不保存 UI 事件队列，调用方也不能再从 action result 和 state 两处消费事件。

## Application

`BattleService` 是 `GameSession` 的薄门面，对外接收 `SpecialBattleRequest`。内部由：

- `BattleStateFactory` 装配普通、竞技场和珍珑战斗；
- `ProceduralBattleCharacterFactory` 生成随机敌人和难度强化；
- `ZhenlongqijuBattleFactory` 处理珍珑专属内容；
- `BattleSettlementService` 预览并应用奖励；
- `BattleCarryoverService` 回写角色资源并恢复队伍资源。

施法命令完成时，宿主把本批消息交给 `BattleService.PublishGrowth`，仅为同一会话内
仍属于队伍的我方角色发布升级与变动通知。战斗飘字负责显示升级，宿主不再重复弹出通知。

[战斗模式与场次](battle-modes.md)由会话持有的 BattleService 管理。BattleChallenge 绑定原选项，BattleStage 绑定一次建场；选人后传递同一实例，BattleRuleSettings 持有本场不可变参数。场次和挑战复用 ModState 的两层窗口，失效时拒绝旧场次的建场、预览与回写。

[连战](battle-series.md)由剧情运行宿主调度，关号、实际开场序号、候选来源、原选项分别保存。每次选人到战果使用独立请求，先关场再询问续战。原剧情只收到最终结果与末次结算引用，取消无引用。

[关间恢复](battle-carry.md)由 series.carry 显式启用。战场关闭前冻结正式队员的结算值，清理共享资源；新场布阵通过后，按队员与技能来源恢复一次，在开场效果前完成。暂停只保存已结算路径、原归属、挑战域和携带值，不保存运行窗口。恢复时按路径复算关号与预算，重新分配场次和请求；剧情执行中断沿用会话检查点回滚。

[战斗统计](battle-statistics.md)由发起入口按挑战启用。扣血、恢复分别记录请求、修正和实际值，死亡仲裁在同击复起之后确认击杀。战斗状态提供不可变的本场快照，结算面板只读；剧情请求成功回报后按实际场序追加，关间检查点携带已完成场次。统计不触发收益或档案写入。

[挑战进度、战果与奖励展示](challenge-display.md)说明单场和整组统计、暂停恢复提示、预计与实发、日志回看及换档边界。

[挑战奖励](battle-rewards.md)启用时，面板只负责本场确认。剧情宿主核对当前请求、实际场次和终局路由，关闭战斗域后交给挑战结算。挑战号决定幂等性，末场引用还包含入口、原选项、实际场序、候选和战场。档案保留完整收据；各存档仅保留本分支的有序挑战号。写入沿用 PaymentJournal 的自动档与档案联合提交，付款凭据和奖励凭据各自校验，互不要求对方的能力声明。

[出战与布阵](battle-deployment.md)按入口解析阵营与坐标，按场次创建正式队伍的选人快照。面板只编辑所选键；出战资格、可用位置与队伍版本由 BattleDeploymentPlan 统一核对。建场前先分配绑定，再按队序分配其余空位。取消释放本场草稿，不向 Party 写入备份。

[随机阵容](battle-encounters.md)只在场次通过校验并提交建场后按随机出战位顺序抽取，复用会话 RuleSampling 与 IRandomService。抽样器、排重与生成结果分别属于会话、一次建场与本场规则。生成的敌方副本与其他参战者使用同一个临时装备工厂，生成来源和单位键可供后续首领阶段判定。候选不足时回到布阵入口的取消分支。

[战场临时规则与增援](battle-field-rules.md)由 BattleState 持有。开战时建立阶段和观测基线，逐时间刻、最外层动作提交后检查事件。先采样后执行，按序切阶段并重验援军落点，再将消息交给宿主。临时修正只参与 BattleUnit 投影及施招资格，预览复制阶段、次数和名册。BattleStage 结束时清理，永久成长仍以人物实例为准。

不保留字符串/数组构建重载或测试专用公开入口。

## Presentation

`Game.Presentation` 是普通 .NET 程序集，只依赖 `Game.Core`。战斗流程包括：

- `BattleFlowStateMachine`：串行分发标准化 UI intent、校验状态转换，并丢弃来源状态已经失效的排队输入；
- 各 `IBattleFlowState`：负责进入/退出、允许的后继状态、当前交互能力、规则操作和后续转换；
- `IBattleFlowContext`：声明规则命令、AI、演出、结算和视图提交所需的宿主能力。

普通输入入队后等待前一项结束。处理器失败时仅向当前调用方报告异常，后续输入仍会检查自己对应的状态版本。投降与自动战斗立即登记，再排队恢复流程。[控制权策略](battle-control.md)按玩家偏好、阵营、状态、阶段确定行动归属。自动决策跨移动、帧等待时复核场次、行动号、行动对象、生命代次、接管版本和目标。已移动的托管重选只使用当前格；迟到选择和释放后的请求失效。这里不引用 Godot 节点、信号、资源或 Tween。普通 .NET 测试直接引用该程序集。

## Godot

[战斗反馈](battle-feedback.md)使用既有选点高亮和提交后的单位状态。范围只读覆盖格，不投递消息。事件模板只接收 BattleFact，按独立的浮字和日志通道替换原文；同场按消息对象去重，延迟动作核对场次与会话。

`BattleScreen` 保留为场景根脚本和控制器装配点。普通类分别负责：

- `BattleFlowContext`：实现 Presentation 定义的宿主能力，集中适配规则命令、AI、演出、结算和视图提交；
- `BattleBoardController`：被动渲染棋盘单位与目标高亮；
- `BattleActionPanelController`：被动渲染行动按钮、技能和物品/状态面板；
- `BattleEventPresenter`：Fact、Cue 的宿主呈现；Trace 当前保留给按需诊断，不进入玩家表现；
- `BattleSkillPresentationController`：技能与移动演出；
- `BattleSettingsController`：速度、自动战斗和设置；按钮操作立即影响本场运行态，但只在战斗结束时统一持久化；
- `BattleSettlementController`：carryover、奖励和结束 Task。

战斗设置中的“战场自动行动时隐藏操作栏”默认开启，由用户设置持久化。开启后，底部技能栏、头像和行动按钮共用
`BottomHud` 显示根节点，依据本次实际控制权显示。我方强制手动时可操作，强制电脑时隐藏。玩家偏好单独保存，选择下一行动交接时本次操作栏保持原控制方式。

Godot 画面采用动作级提交：`RenderInteraction` 只更新高亮与操作能力，
`CommitBattleStateToView` 才把规则态中的单位、血条、Buff、位置和败北状态提交到棋盘。
技能或移动进入 `PresentingActionState` 时先清除交互高亮，规则可以即时结算；演出完成后再提交最终状态，
避免败北单位在攻击动画结束前消失。玩家与 AI 动作共用同一演出和提交边界。
技能触发的强制位移经 `Moved.EffectDestination` 安排在命中演出内，等待完成后再提交棋盘。

[战斗外观与技能特效](battle-visuals.md)在单位提交时选择当前状态的外观，按生命代次取消旧播放。技能只读取已决的招式、作用格和方向，在既有施放时点叠加一次性图层。方向帧通道复用媒体索引与会话代次，不推进战斗时序。

[声音绑定](sound-bindings.md)按实际施放和已提交事实分通道选曲。短音沿用音效池，检查战斗、会话和单位生命代次；播放及结束不向规则层回写。

[演出时序](presentation-timing.md)按战斗实例串行处理移动、休息和技能，单次技能按结果对象防重。并行的反馈与各格命中演出汇合后才处理强制位移。跳过只缩短当前动作，保留日志及终点；关闭取消队列，不推进旧场次。浮字和语音独立于规则时钟。

普通战斗按存活阵营判胜，原版平局由外层按我方失败处理。启用 [特殊胜负](battle-objectives.md) 的场次在开战、逐刻、行动开始、移动与行动结束时先完成本批战场事件，再按优先级裁定并封存 BattleDecision。轮询只读，时间轴可以在没有下个行动者时结束。演出时若已有结果，不接受迟到的投降；结算面板等待演出完成。剧情按场次结果分支，只有我方获胜可进入胜利结算。

## 施放费用、计次与组冷却

[rules.foundation 1.2](battle-skill-budgets.md) 可按技能覆盖基础耗内、指定按施放、首次命中、实际生效或逐击支付。未写 chargeAt 时按以下默认流程。延后收费时只预留一份，逐击只在有额度的主击上结算，首笔实际收费启动冷却。战斗菜单显示单价与次数余额。

rules.foundation 的 budgets 绑定玩家选中的招式；奥义替换时沿用选中来源。先结算 BeforeSkillCost，mpTable 用招式等级和原费用、当前费用及两者差值求值，结果须非负且不超 int 上限，向下取整。预览及实算共用，实扣时登记本场本单位次数。limit 省略不计次；默认按来源选择键隔离，共享 counter 的 limit、countFree 和 chargeAt 必须一致。countFree 默认 true，设 false 时内力及怒气均为零的施放不占次数。默认计数按成功施放计，命中与否不影响。失败不传播。

现冷却加 max(0, 基础冷却 − reduction − categoryReduction)，基础取 baseCooldown 或招式值，加法到整数上限为止。一次性向本人有效列表中异名同 group 的招式传递，取高不回流；空组不传。decayEvery 默认 1，按战斗全局整轮倍数递减，0 关闭自动递减。重置冷却不返还次数。未绑定招式仍按旧流程。
