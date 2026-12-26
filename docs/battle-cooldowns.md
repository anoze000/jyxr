# 冷却时钟、提前补偿与主动刷新

定义或整体替换效果的包必选 `rules.foundation` 1.9。原版未声明时，仍按原有 50 刻与[技能预算](battle-skill-budgets.md)推进。主动刷新不恢复单场次数、已扣费用或战斗标记。

## 自然扣减和提前行动

在 data/rule-bindings.json 里任选：

```json
{
  "cooldownClock":{"id":"ridge.clock","interval":55,"includeInternal":false},
  "earlyCooldowns":[{"id":"ridge.credit","source":{"kind":"talent","id":"ridge_turn"},"credit":25}]
}
```

- 同一组合只允许一份自然时钟。在状态推进后、行动量增加前，场内时标为 interval 的正整倍数时推进一次。接受 10 至 100 的整数，越界取 50。throughTick 可指定非负截止时标，等于时仍处理，超过后停止自然扣减和补偿，不代替胜负条件。物品正剩余扣一；外功、内外子招、特技按各自 decayEvery 推进，0 冻结自然扣减。includeInternal 默认 true，false 排除内功本体。
- 提前补偿按战场单位独立记账，初始时间和余量均为零；同场复起保留。每次通过行动资格检查后、行动开始状态与跳过判定前，汇总该单位此刻匹配的来源。可填 actor 限制角色定义，来源沿用属性绑定的 source，含天赋、装备、内功门槛和状态等。每项 credit 为 1–50。无有效来源也更新时间，已积余量保留。
- 相隔小于 50 刻时，累加“50 减间隔”和可用幅度的较小者，到 50 只扣一次并保留余量。这个 50 独立于自然间隔。只减外功及子招、当前装备内功的子招、本人用物冷却各一点，排除特技和内功本体。例：时标 20 时余 35，时标 55 幅度 25，累加 15 后触发、余 0。
- BattleTrace.Cooldown 可查变化前后、来源选择键、物品、补偿和余量。累计值战斗结束后失效。

## 击杀后刷新

击杀确认时另需包必选 `rules.windows` 1.1 或以上。以下词条可挂在天赋、装备等来源：

```json
{
  "type":"hook","timing":"OnKillConfirmed","windowKey":"ridge.confirm","eventRule":{},
  "effects":[{"type":"reduce_cooldown","scope":"selected"}],
  "continuation":{"checkOnly":true,"counter":"ridge.clear","limit":1}
}
```

只在敌方实际退场、清理结束且没有同击复起时确认。使用一个独立主效果和 continuation，最低值 1，不配 chain。至少一招正冷却实际下降才成功、占次；可用成功或零实得分支。省略 amount 表示清零，正整数表示扣除指定量，最低零。只改持有者，不扣物品、不修改内功本体。允许的其他时机为 OnHitConfirmed、AfterSkillCast、BeforeActionStart、AfterRest；selected 限击杀确认、命中确认、施放后。

|scope|筛选规则|
|---|---|
|selected|只选本次实际施招的那份来源，不连带同名来源或同组其他技能。|
|skill|指定 skill 定义 ID，选本人原生条目，不碰借用、装备授予或衍生实例。|
|group|指定 group 预算组，明确选择本持有者同组所有有效来源。|
|all|外功本体和特技按 names 筛选；所有内外子招不筛名。|
|external|仅外功本体，按本体名称。|
|externalForms|仅外功子招，按子招名称。|
|internalAndSpecial|内功子招不筛名，特技按自身名称。|
|byParent|仅外功子招，按父外功名称；未给 names 时选所有外功子招。|

后五种使用 names 字符串数组；缺省不筛，空数组不匹配需要筛名的部分。自然扣减和主动减免都是减当前值，不会反向触发同组传播。预览只改投影，当前招式看 Cooldown；费用流水里的冷却是收费时的数值，可能随后被清除。
