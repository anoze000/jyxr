# 伤前推位、拆招与付内转移

定义和补丁的所属包均须**必选** `rules.foundation` 1.10，不能借其他包的声明。沿用 [事件窗口](battle-event-windows.md)时还要按所用字段声明 rules.windows。未声明这些规则时不新增抽取、计费或位移。以下为可独立替换的字段片段。

## 选定目标后、命中前

在 data/rule-bindings.json 中按玩家选定的技能键提供 openings，普通外功、子招和特技共用。每个技能最多一条。伤前与原有伤后 [spaces.move](battle-space.md) 是两个独立时点。

```json
{"openings":[{"id":"wind.entry","skill":"wind","removeBuff":"veil",
  "excludeSelfImpact":true,"push":{"source":{"kind":"talent","id":"gust"},"chance":0.3,
  "includeSpecial":false,"limitToWidth":true}}]}
```

- 仅处理存活敌方。excludeSelfImpact 缺省为真：技能能影响自身则跳过整条，允许选自己为中心不等于能影响自己。
- 每次选定对象先按通常驱散规则移除施者指定状态，再检查推位来源、特技许可及概率。可省略 removeBuff 或 push 之一。来源复用 RuleSource；引用已被移除的状态不会生效。概率 0 和 1 不抽随机数。
- 从目标原位沿两轴差的符号逐格找空格，遇界外、地形或占位停止，只发布一次终点移动。可设 steps（1–256），默认最远到横向格数；limitToWidth 为假时可走到纵向边界。目标未动时无移动事实。
- 普通招同一对象首段在预留之后、命中之前处理；打空仍移动，首段不因移出原范围而丢失，后段按原覆盖重新验人。特技对已选对象各处理一次，再执行原有效果。特技的精确预览仍返回未知。
- [伤害公式](battle-damage-stages.md)和 energy 可读 distance（取样时双方曼哈顿距离），刷新前沿用快照。

## 段内防御

在 damage[].hits[] 的原有 blockChance 和 blockFactor 旁加入 defence：

```json
{"blockChance":0.2,"blockFactor":0.5,"defence":{"parryChance":0.1,
 "mpRate":1000,"gaugeLoss":10,"aboveMaxHp":100,"atLeastHp":5000,"consumeTurn":"stance"}}
```

命中并算出请求伤害后，先判资格，再拆招，未拆成才格挡，再限伤与后续响应。未提供 defence 时保留原有格挡逻辑。

1. 仅正伤、敌对、技能不可影响自身且守者未晕眩。伤害严格大于生命上限的 aboveMaxHp（缺省 0）**或**至少达到当前生命的 atLeastHp（省略则不启用这项）。两阈值与 mpRate 均用万分比。两种概率直接配置为 0–1，表示已确定的最终概率。
2. 先按未截断的费用检查可用内力，足额才试 parryChance。成功扣整点内力（向下取整），本段血伤和 energy 归零，跳过本段待加的负面状态；以前的状态不受影响。可选 consumeTurn 扣指定已有状态一轮，缺少该状态不阻止拆招。仍是命中，保留原始请求、确认和合法后继。
3. 不足或拆招落空才试原格挡。格挡保留 energy，血伤按原倍率四舍五入，不扣内。拆招或格挡成功仅扣一次 gaugeLoss，最低到 0。段事实 Parried、Blocked 分开，不能用零实损推断拆招成功。
4. 正式施放预览走副本；遇真实概率返回 random。静态攻击估值是选招参考，不模拟状态移除、位移及整条响应。以 PreviewCast 或正式事实确认。

## 攻方以可用内力换转移

在 [OnDamageDealt 的 resource_flow](battle-damage-settlement.md) 中：

```json
{"type":"resource_flow","mode":"drain","resource":"mp","amount":{"basis":"fixed","rate":12},
 "transferMpCost":5,"excludeSelfImpact":true,"fitReceiver":true}
```

只认实际造成正伤、存活且敌对的双方，攻方持有该响应才可支付。excludeSelfImpact 在此缺省为假；显式为真时排除能影响自身的招式。transferMpCost 为非负整数，缺省 0；正费用只用于转移当前内力的 drain。双方技能预留不可花，先按转移前数值报价；申请值为正、对方可扣且攻方付得起才单独记录 MpSpent，之后按余额和接收空间结算。fitReceiver 为真可避免超额抽走。额度由原 continuation.counter / limit 控制，未声明限次时每次合格命中都可触发。技能费用、主动付费和目标实扣分开查看。
