# 致命保护、退场与复起（rules.foundation 1.7）

在使用这些规则的每个包中必选 `{"id":"rules.foundation","minVersion":"1.7"}`。启用包组合后，宿主在本场开启退场名册。低版本、可选声明和另一个包的权限不能代替作者自己的声明。补丁应提供包含完整效果与时机的对象。没有启用 1.7 的组合沿用原有扣血、防败和判果，不插入复起抽样或存档字段。

## 选择时机

|时机|作者可以做什么|后续行为|
|---|---|---|
|BeforeDamageApplied|与[分伤、吸收](battle-damage-settlement.md)同窗排序。用 limit 抢先保命。|以该位置的剩余伤害判断致命；后续仍可分摊、抵伤。对同一承伤者保留生命下限，后续放大不重复收保命费。|
|BeforeLethalDamage|只接受 limit。分摊和吸收之后，确实要扣光生命才尝试。|仅允许减伤的伤害可进这两个扣前保护；结果影响实际扣血，不记治疗。|
|BeforeDefeated|受击和增怒后仍为零，可用 recover、write 或 mark_defeat。|共用原防败优先序。首次成功结束候选，未成功才轮到后备。|
|OnDefeated → AfterDefeat|登记实际退场，通知既有败北效果，撤销依赖来源的贡献。之后可在 AfterDefeat 用 revive 复起本人。|同击已复起则不确认击杀。仍败北、同一死亡序号、敌对才触发来源的 OnKillConfirmed。|
|行动及技能|以后可由队友在独立技能或指定 Hook 使用 revive。|只移除真正返场的记录，不追溯取消先前已确认的击杀。|

同窗依次按优先级从高到低、来源层、提供者场序、来源序、词条序执行。来源失效跳过。需要跨来源尝试键、互斥组、字段条件或写入时另声明对应的 [rules.windows](battle-event-windows.md)。保命和复起钩子各用一种独立主效果，不开放任意递归效果链。

## 例一：生命不足三成且将被击倒，保留一点血

```json
{
  "type":"hook","timing":"BeforeLethalDamage","priority":30,
  "effects":[{"type":"lethal_guard","id":"bank.stay","mode":"limit","below":3000,"hp":1}],
  "continuation":{"limit":1,"counter":"bank.stay","checkOnly":true}
}
```

29/100 遭受 29 点，实扣 28；生命恰好 30/100 或只受 28 点均不触发。已剩 1 点且致命，实扣 0 仍算一次保护。省去 below 则不要求低血量。触发门槛以该次伤害扣前的当前血量和上限严格比较，不用扣后的零血。单场次数归持有单位；共享计数可用相同的 counter，检查次数可用 [success_count](battle-conditions.md)。无后继用 checkOnly；有后继只设 onSuccess，不设置 onMiss、onZero，最低成功值为 1。后继授予状态按 [1.6 状态规则](battle-buff-rules.md) 独立处理，受阻不会回滚已经完成的保护。

|字段|语义|
|---|---|
|id、mode|id 为非空稳定键。limit 限制扣血，不凭空回血；recover（缺省）走回复修正，实际回复为零则失败；write 直接写入并受上限约束。|
|hp、hpRate|固定正整数或万分比 1–10000，二选一，缺省 1 点。比例向下取整为零时跳过。扣后以该候选执行时的上限为基数。|
|origin、blockedByBuff、below|可限制伤害来源、禁用状态和扣前生命万分比门槛。引用需能解析。|
|chance、firstWithTalent|概率 0–1，缺省 1。指定天赋持有者首次成功前可免抽；用 id 记录该项成功历史，独立于 continuation 的共享次数。条件与可支付性先于本项抽样。|
|mpCost、mpPerDamage|非负固定费用加传入量乘单价。扣后采用传入量而非实际损失。不能占用预留内力。|
|limitCost、maxMpRateCost|仅扣后。按代价前最大内力的万分比，扣本场最大生命 hp 或最大内力 mp。生命上限至少 1，内力上限不得低于预留。不会永久改动人物。|
|mpRate、rage|成功后按新内力上限的万分比申请补内，怒气为目标值。未写则不额外恢复或重设。|

例如扣后首项为 `{"type":"lethal_guard","id":"bank.probe","mode":"write","hp":1,"continue":true}`。它只写血，保留后续候选，不能带收费、次数、后继、互斥占位、成功字段写入或成功提示。后备均失败时，若仍有血且未标死则存活。单独的 `{"type":"mark_defeat"}` 只标记本次败北；即使之后把血写为 1，也以标记退场，名册保留裁决值，场上生命归零，无成功费用或奖励。标记优先级须在成功截停之前。

## 例二：在指定空格救回同队角色

```json
{"type":"revive","hpRate":5000,"mpRate":1000,"pick":1,"placement":"preferCenter"}
```

可直接放入技能 effects。作钩子主效果须加 continuation，按实际复起人数判成功，最小值 1；可配 onZero 做无人返场的备选。支持 BeforeActionStart、AfterRest、AfterActionEnd、OnHitConfirmed、AfterSkillCast 和 AfterDefeat，只有命中、施放后和技能本身可用指定格。AfterDefeat 固定原格、本人、pick 为 1；已有队友先倒下也不会抢走本次复起。若需要技能成功才付费，配置 [chargeAt 为 success](battle-skill-budgets.md) 并把复起设为唯一实效。

1. 只看本场已完成清理的同队记录。按退场先后，以 requireTalent 要求、excludeTalent 排除。两者都给时，默认排除优先；preferRequired 为 true 时满足要求即可。
2. 单选时可用且匹配原退场格的指定中心优先。否则 pick 正数从 1 起，越界取末；0 从候选中随机一人；-1 按序全选。默认 1。资格筛选后才按序号选，受阻者不自动让位给别的序号。
3. placement 缺省 original（各自原格），center 只认指定空格且不允许全选，preferCenter 优先指定空格再回各自原格。每格只能成功落一人。提交时再核身份、代次、资格、占位、地形与未决预留；失败者保留原记录。
4. keepBuffs 默认 false，复起清除残留状态；true 保留尚有效的状态。先前因来源退场而撤销的贡献不会恢复。按返场上限乘 hpRate（1–10000）和 mpRate（0–10000，默认 0）向下取整。501/99 用 5000/1000 得 250/9。生命取整为零则不落地。rage 默认 0，行动条清零，单场次数和冷却沿用。
5. 记录按退场流水号移除，生命代次加一。命中双方任一方复起时，该次命中绑定的连续追击、反击和后继停止；施者复起也会终止旧招剩余段与新扣款，已生效段、费用和当场次数保留。独立新命令可重新选择目标。旧目标快照和本击剩余段不追打新生命；跳过上一击对新生命的命中附效和来源钩子，基础吸血仍以已发生的伤害计。新施放重新取目标。命令结束后按存活阵营判果，无人生还平局。

## 读取结果与使用边界

BattleFact 的 Life 记录来源、结果、代次、血量、费用及相关退场流水、落点。limit 的 HpAfter 是该时点预计值，最终扣血查 Damaged 的 Receipt。单位仍可按 ID 查询，退场后不占格、不计入存活、不能用普通回血绕过复起。BattleState.Fallen 只保留未复起的本场记录；换场用新战斗单位和新名册。

PreviewRevival 只列候选、可用落点和预计血内；受阻返回空落点。随机选择只列可能项，不抽样，AI 以可恢复生命估值，随机项取平均。预览不执行钩子、扣费或提交。特殊模式的判果、连续战携带和全套组合预览需由相应流程另行验证。

[效果定义](../src/Game.Core/Battle/DefeatRules.cs) · [扣血与裁决](../src/Game.Core/Battle/Engine/Resolvers/BattleDamageResolver.cs) · [保命](../src/Game.Core/Battle/Engine/Resolvers/DefeatResolver.cs) · [名册](../src/Game.Core/Battle/BattleState.Defeat.cs) · [专项验证](../tests/Game.Tests/Battle/DefeatRuleTests.cs)
