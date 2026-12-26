# 战场空间：选格、目标快照与位移

内容包在 mod.json 的 capabilities 中必选 `{"id":"rules.foundation","minVersion":"1.3"}`，在本包 data/rule-bindings.json 声明。原有 [1.2 计费](battle-skill-budgets.md)、[1.1 条件](battle-conditions.md) 仍可组合。仅依赖其他包、声明可选或在其他包声明不能代替本包必选。示例：

```json
{
  "items":[{"id":"mist.area","item":"mist_dew","area":{
    "range":2,"shape":"plus","size":1,"injuredOnly":true,
    "policy":{"order":"near","selection":"snapshot","sight":true}
  }}],
  "spaces":[{"id":"mist.gust","skill":"mist_wind","side":"enemies",
    "policy":{"order":"near","selection":"live","sight":true,"requireOccupied":true},
    "move":{"direction":"push","steps":2,"collision":"stop"}}],
  "budgets":[{"id":"mist.price","skill":"mist_wind","chargeAt":"eachHit","limit":3}]
}
```

这里需要已有的消耗品 mist_dew 和可施放的普通外功 mist_wind。物品的 useEffects、cooldown、consumeOnUse 和招式的 targeting、cost 仍在各自定义内。每个规则 id 在整套绑定中唯一；同一招式只允许一条 spaces，另可独立绑定一条 budgets。同一物品只允许一条 items，标签展开后也要唯一。已有 user、allowStorage 与 area 写在同一条。重复、未知引用、非法组合在装配时拒绝。

## 先选中心，再确定覆盖

- 中心是棋盘内一个点。招式沿用实际 castSize、canCastAtSelf，范围物品使用 area.range（曼哈顿距离 0–256，含端点）。requireOccupied 默认为 false，设 true 要求中心有活人；不保证该人会受益。AI 以移动后的施放格为准，原位置腾空。
- 物品的 area.shape 与 area.size 必填。size 为 0–256。single 取中心且尺寸须为 0；plus、x、star 取中心加对应方向延伸；ring 是曼哈顿等距圈；square 半径为尺寸整除 2；fan 从中心向前展开；cleave 取横切三格；line 从施放者前一格向前，至少一格。方向沿差值较大的轴，相等优先横轴，自点用朝向。招式复用原有影响形状和修正后 impactSize。
- policy.sight 默认 false；true 时同时核施放格到中心、中心到各作用格（line 从施放格起）。障碍格挡视线，斜过角时任一侧堵塞即挡，人物不挡视线。所有形状裁剪到棋盘内。高亮影响格不扩展可点中心。
- policy.order 默认 shape（形状生成顺序），row 先行再列，near / far 以施放者为起点按曼哈顿距离近先 / 远先，同距沿用形状顺序。若只能支付一击，首个符合条件的目标优先。

## 谁会结算

|配置|执行语义|
|---|---|
|policy.selection = snapshot（默认）|先冻结有序的合格单位。对象移到覆盖内另一格仍跟随；移出、阵亡、失去资格则跳过。新进入者不顶替。|
|policy.selection = live|固定格序，轮到每格时按当时占位重选。已走过的格不重扫。|
|policy.repeat|默认 false，整次按单位去重。仅实时招式可显式设 true，同一人移入后续格可再中，每次命中按 [F30](battle-skill-budgets.md) 预算处理；不允许物品或名单模式重复。|
|spaces.side|default 沿用难度、友伤和奥义规则。enemies 只选敌人，allies 同队，self 仅自己。自身仍须允许 canImpactSelf。只适用普通外功及子招，歧义引用和自定义特技拒绝。|
|items.area|仅普通消耗品，允许战内回血内（固定或百分比）、怒气、加状态和解毒。selfOnly、injuredOnly 默认 false，可限制本人或未满血。给别人用仍需 CanUseItemOnAlly 且同队，逐人检查 user 和冷却。旧两格限制只用于普通单人用药；范围物品限制的是中心。|

普通单人模式下，能给同伴用药者点两格内空格会回到选物；范围物品允许空中心。物品悬停建立计划，直接点击则即时建立。提交核当前行动、原使用者位置、物品条目和中心，生效前逐人复核。只发一次 ItemUsed，受用者分别累加冷却，整次依 consumeOnUse 消耗一件。无人可用保留行动，若只有冷却阻挡则显示最短等待。正常难度与忽略冷却沿用原规则。没有 injuredOnly 时，允许满血者受用，不按实得数反推退费。

招式在解析实际招式后、BeforeSkillCast 前定格，按选中招式找规则；主击判定前复核来源、占位、存活和阵营，再查逐击预算。合法空挥仍遵守原收费时机。AffectedUnitIds 是去重后的尝试名单，逐击次数看支付轨迹；ImpactedPositions 是有序覆盖。未声明 spaces 的普通招式仍按原参战顺序结算。棋盘和 AI 读初始几何，不提前抽奥义、模拟后续推移或保证命中。

## 位移和回位

move 可省略。普通主击确认且未抑制命中特效时，在命中窗口和招式附加状态之后尝试移动原目标。转给他人的伤害不把位移转给代受者。steps 为 1–256；direction 默认 push（推远），pull 拉近。沿主轴每次移动一格，不能穿墙、出界、穿人或把对象拉过最近点。不能移动已死亡、离场、自身或失效对象。

collision 默认 stop，保留已走到的最后合法格；return 先验整段，任一步不通都停在起点，不产生假移动消息。每个实际步发出 Moved 和 EffectDestination，更新当前行动位置，不消费主动移动力，不重放主动移动窗口。取消主动移动前核起点空闲且可走，失败保留原轨迹、朝向、余力及位置。成功才恢复。

## 工程入口

[空间与位移](../src/Game.Core/Battle/BattleSpace.cs) · [物品计划](../src/Game.Core/Battle/BattleItemPlan.cs) · [招式入口](../src/Game.Core/Battle/Engine/BattleEngine.Actions.cs) · [装配](../src/Game.Content/Loading/FoundationLoader.cs) · [回归](../tests/Game.Tests/Battle/BattleSpaceTests.cs)。计划仅在当前战斗行动内有效，不写档。
