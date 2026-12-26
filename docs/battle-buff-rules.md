# 战斗状态：叠加、覆盖、驱散与寿命

定义或补丁作者应在本包 mod.json 中必选 `{"id":"rules.foundation","minVersion":"1.6"}`，saveImpact 至少 gameplay。新增字段逐包检查，不能借用主包或其他扩展的声明。状态放 data/buffs.json。没有 buffRules 的旧定义继续按等级优先、同级比较余轮处理，高级短时可覆盖低级长时；未声明策略也不增加抽样或存档字段。写空对象即选用下述新默认值。

```json
[
  {"id":"mist","name":"流岚","isDebuff":true,
   "buffRules":{"perSource":true,"level":"add","maxLevel":4,"duration":"max",
                "enemiesOnly":true,"clock":"actionEnd","category":"seal"},
   "affixes":[{"type":"hook","timing":"AfterBuffRound","effects":[
     {"type":"add_mp","target":{"type":"self"},"value":2}]}]}
]
```

## 施加与合并

1. 技能或效果按原入口先判定本次是否附加。战果丢弃本击待加负面时跳过该条，既有负面和正面照常处理。进入状态结算后，先判来源及敌我资格、自定义免疫和圣战，再按 AntiDebuff 抵抗。enemiesOnly 及 ignoreResistance 仅适用于负面，后者只跳过抵抗。immuneWhile 填持有者必须没有的另一状态 ID。默认布尔项均为 false，只有 dispellable 默认为 true。
2. 施加者 BeforeBuffApplied 可强化或取消，再查资格，以提交时的有效实例合并。持有者内按状态 ID 唯一；perSource 再按施加者战场 ID 区分。不同施加者同一行动也各有独立贡献、周期及移除。requiresSource 在来源确认败北后撤销其贡献，计时边沿也检查来源有效性。作用于本次战斗，来源不是永久天赋或装备的身份。
3. reapply 默认为 merge。level 与 duration 各选 max（取大，默认）、keep（保留）、add（相加）或 replace（取新），再分别截到 maxLevel、maxDuration（正整数，默认 2147483647，先用宽整数求和）。请求等级允许 0，时长至少 1。5 级余 8 加 7 级 2 轮默认得 7/8；first 保持 5/8；replace 强换 7/2。后两种整项策略不混用非默认分轴和 resetClock。
4. 普通刷新保留原来源、行动序及部分计时；resetClock 可重置周期及首轮跳过。强换使用新来源和新时钟，占用原位置并通知旧实例 replaced。无实际变化不计分支成功；强换视为提交。首次入列才发 OnBuffApplied。已在同一状态键的施加链内时拒绝重入，退出后可再次施加。刷新换代后原快照不再扣时或响应。AI 以同一合并规则估算价值差，概率只折算期望，不预执行钩子。
5. 单次 apply_buff 可用 reapplyBuff 指定 first、replace 或 renew；只用于带 buffRules 的状态。renew 只请求更新已有实例的时间，等级保留，时长仍服从 duration；目标没有该实例则失败。例如余 1 请求 3，keep 为 1，max 为 3，add 为 4。

```json
{"type":"apply_buff","target":{"type":"self"},"buffId":"mist","level":1,"duration":3,"reapplyBuff":"renew"}
```

上述 self 片段适用于允许自施的定义；若配合上面的 enemiesOnly，改从施加者对敌方 target 调用。

## 计时与移除

|字段|语义|
|---|---|
|clock|timeline 默认每 50 个战场 tick，intervalTicks 可改为正整数。actionStart 在持有者行动准备前，actionEnd 在结束响应后，跳过行动也结算其结束边沿。行动时钟不接受 intervalTicks，无法进入行动的单位宜用时间轴。|
|skipFirst|首次到达所选边沿，跳过整个周期；不按施加者的行动数推算。|
|pauseWhile|引用持有者另一状态。以该单位本次边沿开始时的快照为准，只暂停扣时，周期效果仍执行。引用和 immuneWhile 均须存在且不得自指。|
|category / dispellable|可选非空分类与是否可由一般驱散效果移除。禁止驱散仍可耗尽、自然到期、来源撤销或显式自结束。|

内置周期效果在前。新策略的 AfterBuffRound 在扣时前触发，状态自身只响应自己的周期，最后一轮仍执行；随后复核实例、决定是否扣时，批尾脱离过期实例并通知。旧策略维持扣时后响应。在同一持有者同一边沿中，移除、刷新或替换后新实例不继承旧快照的执行机会。remove_context_buff 只结束当前实例。投影失效时重算属性和资源上限。

remove_buff 按 ID、remove_negative_buffs 与 remove_positive_buffs 按正负筛选。均可加 dispelFilter。先排除禁止驱散项，再按分类、当前效果来源和原列表顺序选取至多 limit 项（正整数，省略即不限）。该批先脱离，后逐项通知，回调新加项不受旧批影响。以下为单个效果和对应的移除观察钩子，分别填入 effects 与 affixes。

```json
{"type":"remove_negative_buffs","target":{"type":"self"},"dispelFilter":{"category":"seal","limit":1,"ownSourceOnly":false}}
```

```json
{"type":"hook","timing":"OnBuffRemoved","conditions":[
  {"type":"context_buff_id","buffId":"mist","removalReason":"expired"}],
 "effects":[{"type":"add_rage","target":{"type":"self"},"value":1}]}
```

可选 removalReason 仅在 OnBuffRemoved 使用：expired 自然到期，dispelled 驱散，depleted 减级或减时耗尽，sourceLost 来源撤销，replaced 强替换，ended 自结束。观察钩子放在仍生效的天赋等来源上。实例自身提供的同名多来源盾消耗自己的层数，外部按 ID 取盾或减级使用首个有效实例。溢出转盾只将净增层数计入新策略的 ShieldLevels。

## 查看结果

BattleFact.BuffChange 记录本次请求来源、实际归属、请求值和结算值。BuffApplied 区分 applied、refreshed、replaced；BuffUnchanged 包括 kept、unchanged、absent、ineligible、immune、cancelled、reentrant、sourceLost，抵抗走 BuffResisted。BuffReduced 仍提供具体减少量，BuffRemoved 按原因区分。强换的新状态与旧实例退场分别看事实类型。战斗日志根据结果显示，反馈不参与数值结算。

参见 [阶段与钩子](battle-effect-phase-hook-design.md)、[伤害干预](battle-damage-stages.md)、[溢出与抵伤](battle-damage-settlement.md)、[装配约定](mod-data-patching.md)。
