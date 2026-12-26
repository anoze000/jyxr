# 战斗反馈 · ui.battle.feedback 1.0

在本包 `mod.json` 的 capabilities 里必选 `{"id":"ui.battle.feedback","minVersion":"1.0"}`。纯显示可用 saveImpact 为 none。以下是可以直接写入 `data/battle-feedback.json` 的配置：

```json
[
  {"slot":"meter","source":"rage","text":"怒 {value}/{max}"},
  {"slot":"range","text":"{cells} 格 · 友 {allies} 敌 {enemies}"},
  {"slot":"float","event":"damaged","text":"{critical|重创|受击} {amount}","style":"harmful"},
  {"slot":"log","event":"damageAbsorbed","text":"{name} 花费 {spent}，抵消 {prevented}。"}
]
```

## 四个显示位置

- **meter**：每人最多一条额外读数。match 可指定人物定义 ID，优先于全员配置。按已提交的战斗状态重绘。正数才显示；阵亡、隐藏血内条或值降至零以下时隐藏。标题可读 name、value（原数）、max、percent（向下取整，最多 100%）。tooltip 默认为 true，设为 false 可从单位提示移除该行。maximum 可指定正整数作为显示上限。条满后数值仍会更新。
- **range**：技能或道具选点时，仅在合法中心显示，自动加“范围预览：”。x、y 为中心坐标，target 为中心存活单位姓名，centers 为合法中心数，cells 为该点覆盖的不同格数，allies 与 enemies 按行动者阵营统计格内存活单位。人数不代表命中数。与[技能预测](rule-text.md)共存，取消时撤销，不进入日志。
- **float** 和 **log**：消费战斗命令返回的已提交事实，按通道分别替换该事实原有的浮字或日志。可只改一项。技能命中沿用原演出队列；音效、动作和独立台词不受替换影响。仅 float 可写 style：normal、critical、recovery、mana、energy、beneficial、harmful、special，默认 normal。
- 模板采用[单遍纯文本和语言回退](rule-text.md)，可配 locales。每条单行，meter、range、float、log 分别最多 32、96、64、256 字符，建议单位读数尽量短。缺字段值显示“—”，模板整体无法显示时事件回原通道，读数用实值，范围不附加。每包 1–256 条，同一 slot、event、match 在同包重复报错，跨包后者整行覆盖并记录来源，例如 `History("feedback","Float:Damaged:")`。

## 读数来源

|source|key 与缺省上限|
|---|---|
|hp、mp、rage、gauge|无需 key，分别取生命上限、内力上限、怒气上限、100。|
|buffLevel、buffTurns|key 为有效状态 ID，必填 maximum。按单位当前首个有效同名状态取等级或剩余回合。|
|state|必填人物 match 和本包的完整战斗整数键（如 mirror-ward:ward）；默认上限取该次刷新的人物生命上限。|

state 要求本包另有 state.scoped 1.0、rules.windows 1.1 和相应存档影响声明。它读取场内共享变量；同一人物定义出现多个副本时共享该值。要逐人计算可用人物自身属性或状态。读数不写变量，不提供抵伤或扣盾效果。指定人物的来源无值时隐藏，不退回全员条。

## 事件字段

event 用 [BattleFactKind](../src/Game.Core/Battle/Messaging/BattleMessage.cs) 的小驼峰名。移动 moved 由位移演出负责。所有支持的事件均可读 name、id（单位）、detail（原始说明）；不接收调试轨迹、预览或提示指令。状态事件允许 match 指定状态 ID，优先于同事件通配。下列为额外可用字段；缺失回执时不倒推当时数值。

|event|可用字段|
|---|---|
|damaged|amount 实损、requested 原请求、incoming 扣血前、dealt 计入攻击方、source、skill、{critical\|暴击\|普通}、{blocked\|格挡\|未格挡}|
|damageAbsorbed / damageRouted|前者 pool、spent、prevented、remaining；后者 assigned、actual、remaining|
|resourceSettled|resource、requested、paid、received、overflow、clipped|
|buffApplied、buffRemoved、buffUnchanged|buff、level、turns、outcome、source|
|buffReduced / buffResisted|前者 buff、level、turns、lostLevels、lostTurns；后者 buff|
|defeatPrevented、defeatDecision、unitRevived|before、after、incoming、spent、outcome、source|
|hpIntervened|before、after、incoming、amount|
|healed、mpRecovered、mpDamaged、mpSpent、rageChanged、actionGaugeChanged|amount 有符号变动、current 回执余量|
|lifesteal / skillCast / abilityUsed|分别为 amount；skill、skillName；ability、count|

重绘只重读当前条值和范围。同一事实重复交付只呈现一次，数值相同的两击分别保留。切换战场、读档或卸载后丢弃失效的反馈。

若读数所属包还必选 ui.rich-text 与 ui.inspection 1.0，可在战场单位上悬停、固定或连续点查公开的 buffLevel / buffTurns。例如 `{"slot":"meter","source":"buffLevel","key":"reed_ice","maximum":5,"text":"雪幕 {value} 层"}`（需已有该状态）。已有的生命、内力、怒气也在同一张卡里。仅当前生效的读数可查；同名状态重施不延用旧卡。tooltip 为 false 时不提供该状态的点查。退出点查后再操作战场。
