# 实际扣血、伤害转移、吸收与溢出 · rules.foundation 1.5

在声明词条或补丁的**本包** mod.json 必选 `{"id":"rules.foundation","minVersion":"1.5"}`。三种效果放在现有 affixes 的 hook 中，每条只放一个主效果，并给 continuation。只想判定实效时用 `{"checkOnly":true}`。需要触发次数、后继、互斥或共享开关，沿用[成功分支](battle-conditions.md)和[事件窗口](battle-event-windows.md)。普通内容无需启用。永久上限另有授权要求。

## 先弄清一次伤害的四个数

假设攻击请求 100，招式限伤至 40，敌人只剩 30。敌人实际损失 30。用实损的一半回血，申请 15；若自己只缺 5，实际回复 5，剩余 10 可以转盾。直接读取主目标实扣，不从血条前后差、飘字或请求反推。扣血前改血、死亡后复起都不会改变这笔实扣。

|伤害事实 Damage.Receipt|含义|
|---|---|
|Requested|[分段公式](battle-damage-stages.md)输出，格挡和限伤之前；非分段路径为送入结算的量。|
|Incoming|按优先级依次处理扣前效果后，主目标最后待扣。|
|Actual|主目标实际扣除的生命，不含其他单位的损失。|
|Dealt|Actual 加显式计入来源的同伴实扣，饱和至整数上限。|
|Energy|该段声明的独立真气量，缺省 0。只供结算规则引用，不额外扣血或扣内。|

未命中无 Receipt；命中但零伤会留下实扣 0。按原路径处理受击、败北，再由来源的 OnDamageDealt 处理正的 Dealt。三类新效果只响应 Skill 主伤害。二次转移和分摊走既有扣血与死亡入口，不接收原招的收费凭据，也不会继续转发或重复吸血。关闭某类响应时，跳过对应规则及其后继、限次和互斥。估值不执行这些写操作。

## 守方：先分配再抵伤，或先抵再分

```json
[
  {"type":"hook","timing":"BeforeDamageApplied","priority":20,
   "effects":[{"type":"route_damage","mode":"transfer","rate":0.5,
     "target":{"type":"nearby_allies","radius":1,"includeSelf":false}}],
   "continuation":{"checkOnly":true}},
  {"type":"hook","timing":"BeforeDamageApplied","priority":10,
   "effects":[{"type":"absorb_damage","perUnit":1}],
   "continuation":{"checkOnly":true}}
]
```

来伤 100，队友一人，守方内力 30。按上例队友先承担 50，守方抵去 30，余 20。交换 priority，先抵去 30，再分 70，各承担 35。高优先级先执行。

**route_damage**：读取当前待扣，先按 cap 限定参与分配的量，超出部分仍归本人。target 只接受排除自己的 all_allies、nearby_allies，或以它们为来源的 filtered_units。按选择器顺序去重并重验存活、阵营和资格。minimumAllies 默认 1，threshold 默认 0，要求来伤至少达到本人生命上限乘该比例后向下取整。enemiesOnly 默认 true。无合格对象则不动原伤。

- transfer（默认）：参与量乘 rate 向下取整，均分给同伴，未转出的部分归本人。share：先将参与量按本人和同伴总人数整除，再将每人份额乘 rate 向下取整，倍率折减部分不再扣。rate 在 (0,1]，默认 1。各自对应 skip 的 transfer 或 share。
- remainder：primary（默认）将折后整数预算减各份后的余数留给本人，first 给首位同伴，discard 舍弃。301、三人、share、0.9、discard 时各扣 90。keepAlive 默认 false；开启时最多分配至同伴余 1，未能分配的量返回本人。未开启时超过同伴现血的分配不会回送。
- triggerTaken 默认 true，可关闭同伴的受击窗口及受击增怒。includeInAttack 默认 false；选 true 才把同伴**实损**加进 Dealt。Route 分列各人 Assigned、Actual、本人 Remaining 和 Discarded；后继按同伴实损总数。

**absorb_damage**：先按 rate（默认 1）和 cap 求拟抵量。缺省消耗可用内力，perUnit 是每点内力抵掉的伤害，默认 1；费用向上取整。aboveMpRatio 要求当前内力严格高于上限的这一比例。余额不足只抵付得起的部分，保留技能已预留的内力。

给 buffId 则花正面状态层数，不扣内力。可设 scaleByMaxMp=true，令单层抵值为内力上限乘 perUnit 向下取整；结果为 0 不抵。costRounding 默认 ceil，可显式选 floor 允许不足一层的零头抵掉但不消耗整层。例如三层、每层 10，来伤 9、29、39 分别余 3、1、0 层和 0、0、9 伤。Absorption 分列拟抵、消耗、实抵和余伤；后继按实抵，受 skip.absorb 控制。

## 攻方：按已结算的事实回复或转移

```json
{"type":"hook","timing":"OnDamageDealt",
 "effects":[{"type":"resource_flow","resource":"hp","mode":"recover",
    "amount":{"basis":"actual","rate":0.5},
    "shield":{"buffId":"lake_shell","perLevel":10,"turns":3}}],
 "continuation":{"checkOnly":true}}
```

声明对应的正面状态。一次主击触发后已有吸血仍独立结算，请勿给同一份收益重复配两种效果。仅敌对双方、施者存活时生效。skip.dealt 关闭整个来源窗口；skip.lifesteal 关闭回血；其余流转受 skip.transfer 控制。扣款方与接收方不能共用同一角色实例。

|mode|resource|含义|
|---|---|---|
|recover（默认）|hp / mp|按选定基数申请回复，经过既有回复修正，按缺口截断。主目标先前已实扣，此处不再扣一次。可读取已倒下目标的实损。|
|drain|mp|从仍在场的活目标扣可用内力，最多按实扣恢复自身内力。fitReceiver=true 先以接收空间缩小请求，默认多出的量记溢出。|
|siphon|mp|主量同时转本场上限与当前内力。使用双方变更前的值报价，按付款余额、上限下限和收方上限空间截断。当前扣付和上限下降合算一次。主量为正才按 extra 另转当前值，余量不足时只移剩余值；fitReceiver 限制追加段。|
|limit / lower|hp / mp|分别为转上限、只降上限。默认只在本场生效。floor 缺省生命 1、内力 0。scaleCurrent=true 按新旧上限比例调整现值，活人至少 1 血；默认立刻将超过上限的部分截断。|

- amount 和 extra 以 basis 指定基数：actual、requested、incoming、dealt、energy、targetMp、targetMaxMp、targetMaxHp、sourceMaxHp、sourceMaxMp；fixed 以 1 为基数。先乘 rate（默认 1），可选乘 contest，再按 perDistance 除直角距离（至少 1），向下取整。doubleIfLearned 仅本人习得指定天赋时翻倍。sourceMpCap 为施者当前内力的比例上限，cap 为绝对上限。range 限距离，extendWith 指定拥有有效天赋时允许超过距离。距离仍参与除法。
- contest 读攻方 attack 与守方 defence 指定的基础属性。将差值除以正 spread（默认 100），截到 −1 至 1。正值按比例抬高 low，负值按比例降低 high。若施者当前内力更少，且同时提供 behindLow 和 behindHigh，则用这组端点计算。区间未收拢时只取一次随机数，启用 eventRule 时 Draws 记录下界 LowerBound、上界 Chance 与样本 Sample。区间收拢不抽样。
- 每个 damage.hits 条目的 energy 可写独立的无抽样公式，和本段使用同一快照与阵营倍率，不依赖 damage、attack 或 criticalFactor。未配置的真伤不会自动产生真气量。
- recover 的 shield 按溢出除 perLevel 向下取整，按 turns 申请正面状态；scaleByMaxMp=true 则每级成本为内力上限乘 perLevel 向下取整，零成本不转换。沿用当前状态覆盖与抵抗流程。Flow 分开记录请求、支付、修正后申请、实收、溢出、上限变化、截断量与实际接受的盾等级。回复按实收决定后继；只生成盾时返回一次成功。上限模式按实际移动或削减量，当前内力按实际收到的合计值。
- 临时上限只存在 BattleUnit 的投影，角色基础值独立保存，新场重新计算。只有 limit 和 lower 可写 permanent=true，并且本包还要必选 `{"id":"rules.permanentLimits","minVersion":"1.0"}`，saveImpact 必须为 structural。该选项转移的是角色基础点，后续属性公式仍会修正最终上限。游戏平衡、具体费率与永久写入均由作者选择。

[定义与事实](../src/Game.Core/Battle/Damage/SettlementEffects.cs) · [守方分配](../src/Game.Core/Battle/Engine/Resolvers/DamageRouting.cs) · [攻方结算](../src/Game.Core/Battle/Engine/Resolvers/ResourceSettlement.cs) · [专项用例](../tests/Game.Tests/Battle/DamageSettlementTests.cs)
