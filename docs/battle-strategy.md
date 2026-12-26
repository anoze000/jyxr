# AI 评分与行为策略（battle.modes 1.7）

在 [战斗模式或入口](battle-modes.md) 的 parameters 中写 strategy 数组，并声明 [candidates](battle-candidates.md) 和 [deployment](battle-deployment.md)。模式定义、继承、入口和调用剧情的内容包各自必选 battle.modes 1.7，剧情另需 story.flow。策略整组继承或替换；不填写或无人匹配时走已有决策。只作用于自动行动，手动控制与仅休息、仅攻击、修炼等资格仍由原规则决定。

## 松岚关

守关首领先盯住主角，生命严格低于一半时改为突围，优先打竹甲卫。主角托管时尝试留在竹甲卫身边，拦截靠近的敌人。策略可调整优先级，射程、视线和费用等资格始终有效。

```json
{
  "modes":[{
    "id":"pine.base",
    "parameters":{
      "roundScaling":false,
      "deployment":{"required":["主角"]},
      "encounter":{"slots":["captain"],"pools":{"captain":{"templates":[{"id":"守阁人"}]}}},
      "field":{
        "initial":"守关","phases":{"守关":[],"突围":[]},
        "events":[{"id":"换阵","when":"belowHp","watch":"boss","value":5000,"to":"突围"}]
      },
      "candidates":{"fallback":"moveRest"},
      "strategy":[
        {"id":"破阵","actor":"boss","phase":"突围","focus":"character:竹甲卫",
         "weights":{"focus":100000,"move":1},"tie":"shortest"},
        {"id":"守门","actor":"boss","focus":"member:主角","post":{"x":3,"y":1},
         "radius":1,"weights":{"focus":100000,"guard":10,"intercept":20},"tie":"shortest"},
        {"id":"护送","actor":"member:主角","protect":"character:竹甲卫",
         "radius":2,"weights":{"guard":1,"intercept":40,"heal":2}}
      ]
    }
  }],
  "entries":[{"id":"pine.gate","mode":"pine.base","battle":"pine.wall"}]
}
```

## 如何选策略

按数组从上到下取第一条符合 actor 和 phase 的规则。先列首领特殊阶段，再列常态。1～64 条，id 非空且唯一；同一对象的无条件行会遮挡其后同对象的分阶段行。阶段来自 [战场规则](battle-field-rules.md)。boss 使用 [随机阵容](battle-encounters.md) 的首领位。actor 默认 all；actor、focus 和 protect 可用 all、team:1、team:2、boss、member:队员实例、character:角色模板。

- focus：优先受益友军或受影响的敌方。按有正向贡献的实际对象加分，同一人多个效果只加一次。单纯覆盖空中心或满血旁观者没有加分。
- protect：守护当前存活的其他同队对象；多名取最近者计算跟随距离，任一受保护者附近的敌人都可拦截。倒戈或退场即失去保护资格。post：守固定格，不能与 protect 同用。radius 为拦截距离，默认 1，含边界。距离用横纵格数之和。
- preferredDistance：期望与最近敌人的距离；与 radius 均取 0～13。tie 可选 first（默认，平分保留先到项）、shortest（实际移动成本低者）、rank（预排高者，无预排作 0）。再次相等保留先到项。平分不耗随机。
- 同场多策略不叠加。护卫对象、守点与优先对象要写相应权重才起作用。移动后根据新的生命、费用、阶段、目标与站位在当前格重新择优，提交前复核。只保留本次行动的评分依据，不写入存档。

## 怎样评分

下列 weights 为非负有限数，最大 1000000。权重仅控制决策，不改实际伤害与支付。可先小幅调节一项，再比较同一局面的落点和目标。

|项|缺省|用途|
|---|---|---|
|damage / kill|1 / 5000|预计敌方损血、预计击败人数|
|heal / utility|1 / 1|显式生命回复、复起或药品回血；其余状态、内力、怒气及特殊效果收益|
|area|400|每多一个预计受伤的敌人加分|
|friendlyFire / allyDeath|1 / 8000|按已折算的友伤、友方死亡扣分，含自身代价|
|focus / intercept|0 / 0|匹配优先目标、威胁护卫对象或守点的敌人各加分|
|borrowed|1|只乘借技的效果收益|
|mp / rage / cooldown / item|0|按预览内力、气格、冷却、消耗一份物品扣分。多段收费按一次报价估算|
|move / guard / distance|0|按可达成本、离守点或保护对象距离、偏离期望敌距的格数扣分|
|risk|0|按落点四邻的存活敌人数扣分，表示近身压力|

**总分**＝（伤害＋击败＋治疗＋其他收益＋范围＋目标加分－友伤与友方死亡）×来源倍率－消耗＋移动分－风险。效果收益必须高于消耗且总分严格大于 0 才出招或用物；都不合算则按 candidates.fallback 处理，moveRest 仍按移动和风险选位。规则判断采用只读估算，未确定的命中、格挡、触发、变招、连锁和临时位移可能影响实算。

## 预排和特殊估值

以下片段可放在一条策略内。预排默认关闭，普通攻击和借来招式先过可用性检查，再按预排降序；特技不参加普通攻击截断。预排不会加到总分。启用 keepHalf 会提早舍弃低分招，即使高分招随后找不到目标；重视全量搜索时保留 false。

```json
{
  "id":"借招演练",
  "rank":{"harmony":1.078125,"affinity":0.0625,"rage":1,"cooldown":1,
    "shape":{"single":1,"plus":1,"star":3,"line":1,"square":4,"fan":2,"ring":1,"x":1},
    "borrowed":10,"keepHalf":true},
  "weights":{"borrowed":2.5,"move":2},
  "medicine":{"mpDivisor":5,"newBuff":0.03,"detox":0.03,"rage":0.02}
}
```

调和招式用威力乘 harmony；其他用威力乘（1＋适性绝对值 × affinity）。加上气格成本 × rage、招式冷却 × cooldown 和 shape 形状分（另支持 cleave），再乘 rank.borrowed，向零取整。harmony 和 borrowed 默认 1，其他系数默认 0。keepHalf 只保留正分且不低于最高分整数除二的普通攻击。例：64 × 1.078125 ＋ 2 ＋ 1 ＋ 3 ＝ 75，借招预排 750。逐格收益 10 时本人 10、借招 25；移动成本同为 1 时分别余 8 和 23。

medicine 只改已授权用物的估值。回血、回内封顶到缺口，内力按正整数 mpDivisor（默认 1）整除；新状态、解毒命中的中毒层实例、可增加的每格怒气分别按目标最大生命乘 newBuff、detox、rage（默认 0）。省略整个 medicine 则用已有物品估值。specialBase 可填如 `{"skill":"已定义特技ID","selfHp":0,"allyHp":0,"enemyHp":0.5}`；对有有效候选的该特技，按存活的自身、其他队友和敌人生命上限分别加权，非零时替换逐格效果收益，保留消耗、移动和风险。缺省关闭。

调试入口：候选或最终行动的 Assessment 保留策略编号、预排、各项收益、消耗、来源倍率、移动、风险和总分。复核采用同一份来源和目标快照；移动后重新决策。

## 按中心格替代效果分（battle.modes 1.12）

若同一个范围招式在有人和无人的中心应取不同收益，模式、继承、入口和剧情调用包分别必选 1.12。例：

```json
{"id":"空处落笔","rank":{},"centerValue":{"kind":"external","skill":"echo","occupied":0,"empty":37}}
```

将 echo 换成当前包中实际存在的招式 ID。kind 为 external（默认，外功）或 special（特技），同一特技不能再指定 specialBase。按假设移动后的中心占位估值，作用范围仍须有合法对象并通过已有估值器筛选。每条策略可指定一个招式，其他招式走常规评估。省略整项沿用旧算法；指定后 occupied 默认 0，empty 缺值时跳过空格，显式 0 则按 0 计算。两者范围 0～1000000。格分替代效果项，仍乘来源倍率、扣费用、加移动并扣风险；不改预排、资格或实算。没有移动权重就不额外给分。

`InspectCenterValues` 列出本次匹配招式通过几何和受益对象筛选后的格子，含未入选的估值。Score 为空指无报价，不能当作 0。最终计划仍须用 IsCurrent 复核。该项仅评分，不能生成单位或授权向无受益对象的区域施放。

## 独立特技报价与战中移交（battle.modes 1.12）

在策略行写 `"quotes":[{"skill":"wind","basis":"silver","cap":100000,"side":"enemy"}]`。同特技只能有一个替代报价。先核技能可用、中心和实际受益对象，独立报价不执行通用效果估值。basis 可用 silver（本会话银两）、maxHp（施者上限）、targetHp（中心人物生命）、constant（1）或 blockedStep（以落点到中心的完整向量为步长，探测前方最多 steps 步，首次遇阻或出界返回从 1 起的步号，全通为 0，零向量无报价）。steps 1～32。side 可选 any、ally、enemy；不符给 0。先乘 scale（默认 1），向零截断，再加 offset（默认 0），最后夹到 ±cap。数值绝对值最多一百万。负分可查，不施放。重复估值不付费、不移动、不抽数。

parameters 可另写下例，按数组顺序在本行动本人发动的技能实际造成敌方损血后结算。须由模式、继承、入口和调用剧情分别必选 1.12。它会直接影响存档财产，请在有玩法影响的内容包中显式使用。

```json
{"exchange":[
  {"id":"取佩","actor":"team:1","target":"team:2","skill":"echo","slot":"accessory","group":"一次"},
  {"id":"银两","actor":"team:1","target":"team:2","silver":10,"until":30,"chance":0.5},
  {"id":"损失","actor":"team:2","target":"team:1","silver":-500}
]}
```

skill、talent 是本次招式与本人有效天赋，exclude 排除指定目标。每行动每对施受者，同 group 或同独立行只尝试一次。未命中概率、空槽、背包拒收均不重抽。silver 至 until 两端含，按钱包真实余量截断；slot 为 weapon / armor / accessory，默认入玩家背包，toBag=false 明示只卸除。队员原有实例按原编号，临时战场实例入包用正式编号；普通无差异装备回堆。战内 ExchangeReceipts 记录分支和实际差额。战斗预报遇外部移交返回不确定；界面读取收据不再次执行。该规则不替代战后掉落。

### 可选搜索和临时身份（本包必选 battle.modes 1.12）

在已有 deployment 和 candidates 的入口声明。例如：

```json
{
  "strategy":[{"id":"练功","search":{"preferLevel":true,"positions":20,"seed":7}}],
  "adaptation":{"actor":"team:2","mirrorSkill":"echo","refresh":true,"cleanTarget":"team:1","cleanBuff":"lost","selfBuff":"wine"}
}
```

技和状态改成实际登记的 ID。preferLevel 在可用普通外功里按当前等级减本人上限取最小值，满级后独立抽一项；没有合法正收益仍走回退。positions 超限取原地和乱序前 N−1 项（原地可重复）。formLimit 达限后普通仍进，衍生须严格高于当前最低分才替换；training 为真时达限跳过衍生。unitMs / totalMs 是供宿主调用 Preflight 的只读分人和总预算，默认 750 / 1500 毫秒，在候选间检查，不强制中断单次计算，不发布预案。

另一种策略如 `{"id":"同队","search":{"allyLimit":5,"allyChance":0.3,"negative":["lost"],"statusChance":0.5,"statusValue":41}}`：仅评估前五个可用非特技，须覆盖其他同队，按 allyValue 加、enemyCost 减；不能同时启用 preferLevel 或中心、特技报价。没有 allyLimit 时可单独对友方中心作概率筛选。negative 由作者列明按负项估值的状态，不根据名称猜测。固定 seed、行动、坐标、通道决定取样，复算不消耗战斗随机。

adaptation 的 mirrorSkill 仅供非出战队员使用；指定存活敌人，否则攻击最高首敌。临时换内外功、天赋和装备，保留本人特技；战末回原对象，镜像不可转成永久装备。refresh 在行动放行时按内、外功顺序合并新天赋刷新，已有来源和跳过不重复；可清指定对象与自身状态。
