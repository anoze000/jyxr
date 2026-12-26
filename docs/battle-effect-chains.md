# 效果组合、来源和递归限制 · rules.windows 1.2

给反击、追击、连锁施加状态等会引发新事件的词条使用。只需要条件和实得分支时，用[条件和分支](battle-conditions.md)即可。用 [1.1 事件窗口](battle-event-windows.md)管同一事件的尝试与互斥，用 chain 管由一条规则同步引出的多层事件。

## 最小例子

定义包或写入这些字段的 format 2 补丁包在 mod.json 的 capabilities 中必选 `{"id":"rules.windows","minVersion":"1.2"}`。下面的分支同时必选 `{"id":"rules.foundation","minVersion":"1.1"}`。其他包声明、声明为 optional 或只声明旧版本不能代替。1.2 包含 1.1 的窗口能力。若使用 test / write，再声明 state.scoped 及本包字段。

把下列对象放进天赋的 affixes。受击者在结算后反击，按本次自己实际少掉的气血的一半计算；反击至少使对方损失一点才加一点怒气，每场最多成功两次。

```json
{
  "type":"hook", "timing":"OnDamageResolved", "windowKey":"brook.return",
  "eventRule":{"chain":{"maxDepth":4,"maxRules":6}},
  "effects":[{"type":"reaction_strike","factor":0.5}],
  "continuation":{
    "minimum":1,"counter":"brook.return","limit":2,
    "onSuccess":[{"type":"add_rage","target":{"type":"self"},"value":1}]
  }
}
```

- 只需反击时改成 `"continuation":{"checkOnly":true}`。想反击追击和对方的反击，在 reaction_strike 上写 `"includeSecondary":true`。默认只反击 Skill。这个开关不放行状态伤害等其他来源。
- 想追击时用 OnHitConfirmed。命中者追击本次命中的实际目标，伤害标为 ExtraStrike，保留命中招式。OnDamageResolved 则由承伤者反击来袭者，标为 Counter，反击没有冒用来袭招式的技能 ID。两者都经现有伤害管线，不发起新技能命令，不另付技能费或结算一次施放经验。原击受击者的结算先于攻击方的命中后追击。
- 只接受正且有限的 factor。以该事件的实际损失乘倍率，向下截整并封顶到 32 位有符号整数上限。响应时双方须存活、敌对且本次实损为正。无合格对象、结果截为零或实扣为零时，主效果的实得为 0。反击与追击可作主效果或后继；后继不改变主效果的分支结果。它们自带目标，不用另写选择器。
- 主效果只打掉 2 点而门槛为 3，保留 2 点损失，走 onMiss，不记成功。可另写 onZero。条件未通过则连主效果和分支一起跳过。先判外层条件，再在执行时复核响应对象；不要用成功次数推算概率抽取次数。

## 执行和停止

1. 用非空 windowKey 和 `"eventRule":{"chain":{}}` 显式启用。沿用当前时机、优先级、同窗去重和互斥。BeforeSkillCost 禁用链，不能在费用预览中产生反应。每条主列表 1–8 项，使用 continuation 时只能有一个主效果，三种后继合计上限仍为 8。reaction_strike 还必须有 continuation。
2. 根为第一条进入的链规则（深度 1），子规则同步执行并在返回时恢复父节点。同一次施放内可以有多个根，例如普通伤害先触发反击，回到命中确认后又触发追击。不同根独立；需跨根限次时用 counter / limit。根内身份按持有者、时机、windowKey 及来源、提供者和来源序号区分；once=owner 跨来源共用。使用包名前缀，避免无意合并。
3. maxDepth 默认 8，范围 1–64；maxRules 默认 32，范围 1–128。子路径取父子较小上限，所有兄弟共用根的访问记录。计入的是进入过的规则键，包含进入后条件未通过者；不是效果条数或目标数。全局效果栈仍有 64 层保护。进入失败不执行该候选的概率条件与效果。
4. 按声明顺序执行。每段重新选人，段内同一单位去重，列表按顺序逐人复核来源。链效果由持有者发出；事件 source、target 保留原意。按来源选人时缺失来源不会回退到本人。状态换成同名新实例、词条或借用来源失效、旧战场过期时停止剩余部分。已发生的前段和已完成的子规则保留。
5. 带分支时先看主效果实得，执行对应后继。成功且来源仍有效时再读最新值执行 write，完成后记次、发送本规则提示并占互斥组。在此之前同一成功计数器受在途锁保护。无分支的列表按正常完成判胜。写入异常向上传递并释放锁与上下文，不把前段倒回。未启用 chain 的原分支仍在成功后继之前记次。

|诊断结果|何时出现|
|---|---|
|reentrant / repeated|键、计数器或组仍在执行；或键已返回却在同一根下再次到达。|
|depth / budget|超过深度或根的规则数量上限。|
|removed / withdrawn / expired|开始前来源已移除；施放来源失效或执行中来源撤销；战场凭据失效。|
|duplicate / excluded|同事件已尝试，或同组已成功。|
|miss / accepted|条件、限次或实得未达标；或规则成功提交。是否执行过主效果要看 Branch 和 Steps。|

[技能预算](battle-skill-budgets.md)按主技能的结算结果收取资源。追击、反击和其他规则的回复不会替主技能触发下一次收费。

## 如何读记录

- 从 SkillCast.Source 看施放者、角色实例、SelectionKey、原招与实际招、母技、借出者、装备和派生键。原始施放与响应词条可属于不同角色。行动外可以没有 Cast。
- 从 HookDecision 的 Window.Chain 取 Root、Parent、Node、Depth 及 Owner、Origin、Provider、AffixOrder。未进入的候选没有 Node。嵌套时子规则先返回，按标识连线，不按日志相邻顺序推断父子。
- Steps 记录 list 或 main / success / zero / miss、效果作用域、执行对象和 Delivered。对象列表可以包含实得为零的人。分支门槛和主效果合计见 Window.Branch。伤害等事实通过 BattleFact.Chain 的 Root、Node、Effect、Hit、ParentHit 对照。当前同步调用结束就释放访问记录；不写进存档。
- 入口：[链与来源](../src/Game.Core/Battle/Engine/Hooks/BattleEffectChain.cs)、[调度](../src/Game.Core/Battle/Engine/Hooks/BattleHookRunner.cs)、[效果](../src/Game.Core/Battle/Engine/Effects/BattleEffectExecutor.cs)、[回归样本](../tests/Game.Tests/Battle/BattleEffectChainTests.cs)。
