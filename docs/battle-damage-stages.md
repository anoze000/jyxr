# 分段伤害与预计血线干预 · rules.foundation 1.4

给普通外功或内外功的子招配置一段或多段伤害。作者在自己的 mod.json 必选 `{"id":"rules.foundation","minVersion":"1.4"}`，并在 data/rule-bindings.json 追加 damage。每条 id 全局唯一，skill 必须唯一定位，跨包重复绑定直接报错。可选声明、只在别的包声明，均不能替本包启用；新增词条和数据补丁也检查作者。无绑定保留原来的单击路径、顺序和抽样。

## 怎样写一招

```json
{
  "damage": [
    {"id":"lake.waves","skill":"lake_skill","hits":[
      {"formula":{"start":"damage","steps":[{"op":"mul","value":0.8}]}},
      {"formula":{"start":"attack","steps":[{"op":"sub","input":"defence"},{"op":"max","value":1}]},
       "blockChance":0.25,"blockFactor":0.5,"cap":200,"stopOnMiss":true},
      {"refresh":true,"channel":"true","hit":"guaranteed","skip":["lifesteal","buffs"],
       "formula":{"start":"targetHp","steps":[{"op":"div","value":10}]}}
    ]}
  ]
}
```

命中第一段，先用引擎通常伤害的八成。第二段使用同一份抽取攻击减防御，至少 1 点，四分之一机会格挡减半，再限至 200。第二段没命中就收招。第三段重读对方生命，直接取十分之一，必中，不吸血、不附招式状态，仍可被血线规则拦截。示例数值由包决定。

|每段字段|缺省与约束|
|---|---|
|hits / formula|按数组顺序 1–16 段。空对象 `{}` 走普通伤害。写 formula 要给 start 和 steps，允许空步骤，至多 32 步。|
|channel|standard 默认从 damage 起算；true 要自给公式，禁止引用 damage、attack 和 criticalFactor。真伤仍可显式读 defence，也保留阵营倍率和各项响应。|
|hit / stopOnMiss|roll 做闪避、命中窗口和改判；guaranteed 跳过该检查。未命中默认继续下一段，设置 stopOnMiss 为 true 只结束当前对象。|
|refresh|默认 false。首次命中建立攻守快照；true 在本段判定前丢弃旧快照，若落空则留待下次命中才取。每名目标单独起算。|
|blockChance / blockFactor / cap|概率和保留比例均为 0–1，默认 0 和 0.5；正请求量才判格挡，折算后半点向上。cap 可省略或给非负整数，在扣前响应之前限制本段，不封死后续改伤。|
|skip|默认空。只接受下表键，不能重复。无法跳过实际扣血或死亡处理。|

|skip 键|关闭的部分|
|---|---|
|reduce、reflect、transfer、share、absorb|分别关闭扣前减伤（含血线拦截）、反射、转移、分摊、吸收对应的既有响应。标志只控制已实现且遵守该响应的效果，不产生新的转移或护盾。|
|taken、dealt、lifesteal|分别关闭正实扣受击及受击增怒、来源造成伤害及吸血、仅吸血。|
|resolved、confirm|分别关闭扣后 OnDamageResolved、命中 OnHitConfirmed；不影响主击收费或伤害事实。|
|buffs、move|分别关闭这一段附带的技能状态、空间位移。|

从 [1.5](battle-damage-settlement.md) 起，可在段上另写 energy 无抽样公式。守方可配置分摊、转移、抵伤；来源可根据请求、待扣、实扣或计入转移的总实损结算。

## 公式和快照

按顺序执行 add、sub、mul、div、min、max。每步只能给一个 value（有限常数）或 input（下列名字），div 仅接受非零常数。floor、ceil、round、trunc 不带参数，分别为向下、向上、半点远离零、截断。中途不隐含取整；结果乘既有阵营倍率再向下取整，限于 0 至整数上限。避免制造非有限中间值，运行时发现即拒绝。1000 先乘 0.5 后减 200 得 300，反序得 400。

- zero、power、level：零、实际招式威力和等级。按**选中招式**查绑定，若触发奥义按实际结算招式取数，不叠两套计划。独立特技仍按自身的效果列表执行。
- attackLow、attackHigh、defence：计算窗口之后的攻防值。damage 为常规计算含暴击、防御折减和最终修正后的值；attack 为本次抽取攻击，criticalFactor 为暴击倍数（未暴击为 1）。自组公式需要主动乘入倍数、处理防御。首次使用三个抽样输入之一时取一次普通计算结果，同快照共享，单纯百分比或常数不要求攻击抽样。
- sourceHp、sourceMaxHp、sourceMp、targetHp、targetMaxHp、targetMp：快照时的攻守血、上限及内力。index 为本目标当前段号（从 1 开始），previous 为前一段主目标实际损失（首段或未中为 0），二者逐段更新。

## 血线干预

放在守方天赋、装备等的 affixes 内。下例在单场首次满足条件时改血、改伤，成功才通知首绝招：

```json
{
  "type":"hook","timing":"BeforeDamageApplied","priority":100,
  "effects":[{"type":"intercept_hp","below":5000,"offset":1,"damage":1,"clearDebuffs":true}],
  "continuation":{"counter":"lake.line","limit":1,
    "onSuccess":[{"type":"notify_form","index":0,"startCooldown":true}]}
}
```

- 主效果必须单独配 continuation，成功阈值为 1；可用 checkOnly 只判成功。仅本人仍活、允许减伤、当前待扣为正，且（当前生命 − 待扣）× 10000 **严格小于** 生命上限 × below 才触发。below 为 1–10000 的整数。没有“出手前必须高于线”的隐含条件；需要该限制时另加条件。
- 先把现血写为向下取整的血线加 offset，夹在 1 与上限之间，再把待扣设为 damage。二者默认 1，均须非负。写入不算治疗或扣血。clearDebuffs 默认 false，为 true 时略去该主击仍待施加的负面，不驱散已在身的状态。更低优先级的效果仍能继续改变待扣值。只有成功才用掉一次并走 onSuccess；设 skip.reduce 时整个拦截分支不参与。
- notify_form 只用于上述成功后继。index 从 0 起，默认 0，取当前装备内功的招式序列。记一次命中数为 0 的通知；startCooldown 为 true 才置该招标准冷却。没有对应招式则跳过通知，保留已写结果。不会额外发动技能或收取费用。需要场内共享变量时另用 [事件字段](battle-event-windows.md)；仅个人限次可直接用 counter 和 limit。
- 800/1000 受到 300，预计恰好 500，不拦截。收到 301，先写 501，待扣 1，后续无改动则最后 500。上限 1001 时半血为 500.5，预计 500 已低于线。

## 结算、估值与反馈

1. 沿用[空间规则](battle-space.md)的名单或实时顺序。未绑定空间规则时保持原施放的格子和单位次序。每段开始重验攻方存活及来源、守方占位、阵营和覆盖，接着按[预算](battle-skill-budgets.md)预留。失效或额度不足时不回滚已完成的段。
2. 命中检查落空则只记未中，不触发吸血、命中收费、状态或位移。成立后按需建立快照，先攻方后守方 BeforeDamageCalculation，应用公式、格挡、上限、BeforeDamageApplied，再走既有扣血、收费、受击、死亡、来源响应和结算观察。按开关确认命中、附状态和位移。
3. 伤害事实 Stage 记录绑定、段号、通道、命中、格挡、请求值 Requested、最后待扣 Incoming、实扣 Actual 和取值来源 CapturedAt。未中无快照。HpIntervened 单记改写前后数值，FormNotified 单记招式与冷却，不用最终生命差推断实损。
4. BattleDamageEstimator 的 Stages 只作估值，假定命中，取平均攻击、暴击期望及格挡两种结果的加权值；预测剩余血量用于刷新和 previous。估值不抽随机数，不提交费用、状态或干预，不模拟移动、闪避、反应或变更型窗口。实算以伤害事实为准。
