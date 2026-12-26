# 战斗事件窗口：rules.windows 1.1

同一时机可能同时收到人物、装备、状态和场地规则。先选触发范围，再决定需要共用的是一次**尝试**、一个**成功名额**，还是跨事件的**持续记录**。不必编写回调。

多层响应另见 [rules.windows 1.2 效果链](battle-effect-chains.md)。同窗的键只约束本事件；chain 还可约束同步子事件、记录施放及效果来源，并在来源失效时停止后续段。

## 声明和例子

写入 eventRule 的定义包和 format 2 补丁包各自至少必选 `{"id":"rules.windows","minVersion":"1.1"}`。使用状态时还要必选 `{"id":"state.scoped","minVersion":"1.0"}`，在该包的 mod.json 中声明，例如包 id 为 springbell：

```json
{
  "states": [
    {"key":"ring","scope":"action","type":"bool","initial":false,"writer":"rule"},
    {"key":"total","scope":"battle","type":"int","initial":0,"writer":"rule"}
  ]
}
```

在天赋的 affixes 中配置两项：

```json
[
  {"type":"hook","timing":"BeforeActionStart","priority":20,"windowKey":"springbell.signal",
   "eventRule":{"once":"owner","learnedOnly":true,"write":{"key":"springbell:ring","op":"set","value":true}}},
  {"type":"hook","timing":"AfterActionEnd","windowKey":"springbell.record",
   "eventRule":{"test":{"key":"springbell:ring","op":"eq","value":true},
                "write":{"key":"springbell:total","op":"add","value":1}},
   "effects":[{"type":"add_rage","target":{"type":"self"},"value":3}]}
]
```

本人学会后，开始行动时写入标记。结束时只有标记成立才增加三点怒气并将本场累计加一。同包中另一项天赋也可用相同的 owner 键，低优先者便不能为本次行动再试一次。跨持有者共用一份 battle 字段；若需按人限制，沿用个人成功计数，不能把包级累计当作个人累计。

## 执行约定

|配置|含义|
|---|---|
|timing、priority|沿用现有阶段白名单。优先级降序；同级按来源层、提供者在战场的顺序、来源序和词条序。命中前目标先于施者，施者先处理带 Miss 判定的一段，再处理无命中判定的一段；含新规则时两段共用原候选与尝试记录。优先级在各段内排序。|
|windowKey、eventRule.once|eventRule 必须有非空 windowKey。默认 source：同持有者、同窗、同来源与提供者按键一次；owner：同持有者跨来源按键一次。两个模式互不代替。名称按原样比较，建议用包名前缀。|
|learnedOnly|默认 false。true 只接受来源为天赋且持有者本人已学会；仅装备授予不入队。|
|test、write|每条最多一次前置读取与一次成功写回，键为本包 id:字段。仅限 battle、action、hit。读取支持 eq/ne，数值还支持 lt/le/gt/ge。写入要求 writer=rule，set 接受匹配类型的 int、number、bool、text；add 仅限数值。整型须为 32 位整数，数值须有限。支持只写状态的规则。|
|conditions、unlessBuff|通过资格和状态门槛后占用尝试键，按原顺序短路检查条件。unlessBuff 在条件之后检查持有者，已存在便停止，因此前面的概率仍可能消耗一次。引用须有效。|
|exclusiveGroup|同窗首个成功项占组。被排除者不再抽数。仅当需要失败后顺延，给各候选不同尝试键和同一个组。防败以实际接管为准，其他普通效果以完成执行为准；需要按净变化分支时使用 [continuation](battle-effect-phase-hook-design.md)。|

取快照后新增来源不追入，执行前复核来源；同 ID、同一行动内替换的状态也算新实例。失效、域未打开、test 不成立均不占尝试，普通条件或 unlessBuff 不成立已经占用尝试。条件概率走严格小于；0 和 1 不抽样。执行中同键、同组重入受阻，仍有 64 层效果深度上限。成功后才按最新值写回，子事件已提交的累加保留。单次无效写入不会覆盖原字段；异常向上传递并释放在途标记和窗口，已发生的扣血等事实不会整招回滚。

## 时机与寿命

- battle 由当前会话建场和关闭，换场、读档或会话失效后，旧凭据不能写入新场。临时域不进存档。
- action 在 BeforeActionReadiness 前打开，跨移动、查询和发招，AfterActionEnd 返回后关闭。跳过或执行异常清理。普通命令被拒绝时可继续原行动。
- hit 为一次对一个目标的伤害流程，从命中前至命中后及普通技能附加状态。追加伤害、反射、转移等各自嵌套，退出恢复父击次。行动外的周期伤害可有 hit，此时无 action。未打开的域不借用先前的值。
- 新增 OnDamageResolved：受击者在该次扣血、防败和双方响应结算后收到，伤害字段为本人的实际扣血，可为零；未命中提前返回不发出。OnKillConfirmed：死亡事实、OnDefeated 与相关场地清理后，敌方目标仍处于本次死亡，向伤害来源发出，早于后续造成伤害响应。保命、自损和非敌对目标不产生该击杀。两者均须 eventRule；均不自动改装备或发奖。
- BeforeSkillCost 可按当前开放字段判定；预览不建域、不写、不抽、不发决策轨迹。此阶段禁止 write、概率及其他非预览安全效果。无状态时仍可声明 1.1。未选 1.1 的包沿用 [1.0 窗口](runtime-architecture.md#规则表与事件窗口)；不得靠其他包启用自己未声明的字段。补丁整体提供新钩子，禁止把路径指向 eventRule 内部。

## 诊断

实算记录的 HookDecision 中，HookLabels 依次为结果、尝试键、组、来源、提供者、来源序与词条序。Window 给出事件、行动、击次、父击次、优先级、上下文来源和目标（可能为空）及本规则条件的概率与实抽值，范围不包括伤害公式、效果内部和台词抽样。先按 Event 关联，再用 Hit 和 ParentHit 复原嵌套；子事件可先返回。费用计算沿用静默模式。

已进入 [continuation 分支](battle-conditions.md) 的 eventRule 在 Window.Branch 记录主效果目标、实得、门槛和分支；每个候选单独记录。没有进入主效果的 miss 不带 Branch，部分生效的 miss 有实际读数。后继另选人不会改写事件目标或主效果列表。

|结果|含义|
|---|---|
|accepted / miss|执行成功 / 普通条件、已有状态排除、次数或成功门槛未过|
|closed / condition / expired|所需字段不可用 / 前置字段比较失败 / 场次凭据失效|
|duplicate / excluded / prevented|已尝试 / 组已有胜者 / 已被更早的保命接管|
|removed / reentrant|原来源已失效 / 同键、同组或共享计数正在执行|

[配置及补丁](mod-data-patching.md) · [运行时](runtime-architecture.md) · [专项用例](../tests/Game.Tests/Battle/BattleEventWindowTests.cs)
