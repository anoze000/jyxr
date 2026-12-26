# 战斗条件、选人与实得分支 · rules.foundation 1.1

在 mod.json 的 capabilities 中必选 `{"id":"rules.foundation","minVersion":"1.1"}`。主包、扩展包和 format 2 补丁包按各自写入的定义声明；其他包已启用、optional 或最低版本 1.0 都不能代替本包声明。使用 windowKey / exclusiveGroup 再声明 rules.windows，使用 eventRule 至少为 [1.1](battle-event-windows.md)，其中 chain 要求 [1.2](battle-effect-chains.md)。只用条件和筛选无需另建 rule-bindings.json。

## 例：无人贴身时援助气血比例最低的同伴

下列词条放在天赋的 affixes 中。检查敌人是否贴身和同伴是否存在后，主效果只对友军生效。配合第二条同组不同 windowKey 的低优先词条，可让未达到治疗门槛时改为鼓舞。三种回报和成功次数均由包设定。

```json
{
  "type":"hook","timing":"BeforeActionStart","priority":20,
  "windowKey":"apricot.care","exclusiveGroup":"apricot.support","eventRule":{},
  "conditions":[
    {"type":"condition_group","op":"not","items":[
      {"type":"unit_count","selector":{"type":"nearby_enemies","radius":1}}
    ]},
    {"type":"unit_count","selector":{"type":"all_allies","includeSelf":false}}
  ],
  "effects":[{"type":"add_hp","value":10,"target":{
    "type":"filtered_units","from":{"type":"all_allies","includeSelf":false},
    "order":"lowest_hp","limit":1
  }}],
  "continuation":{
    "minimum":3,"counter":"apricot.care","limit":1,
    "onZero":[{"type":"add_rage","target":{"type":"self"},"value":1}],
    "onMiss":[{"type":"add_rage","target":{"type":"self"},"value":2}],
    "onSuccess":[{"type":"add_rage","target":{"type":"self"},"value":3}]
  }
}
```

## 判定次序

1. 先执行原有[窗口仲裁](battle-event-windows.md)。尝试键管本窗尝试，成功计数管本场达标。若声明了次数上限，达到上限后跳过条件抽样。
2. conditions 顶层仍为依次全部满足。condition_group 的 op 可为 all（首假即停）、any（首真即停）、not（取反，恰一项）。items 不得为空，组合树最多四层组、含组共 32 个节点。旧的纯平铺列表沿用原规则。命中阶段路由用的 context_hit_state 只能放在顶层，仍按原限制校验角色和时机。所有分支在加载时检查，包括运行时可能跳过的项。
3. unit_count 以 selector 的最终结果计数；success_count 以 counter 读取本战该单位的成功次数。min 缺省 1，max 缺省不限，两端均含；查零必须写 `"min":0,"max":0`。后者和 continuation 使用同一个键，建议加包名前缀。读取不占次数。例：`{"type":"success_count","counter":"apricot.care","min":1,"max":1}`。
4. 概率项只在访问时按原顺序判定。BeforeSkillCost 的预览和实算均拒绝藏在组合内的概率及所有后继，纯条件可反复读取。条件未过或 unlessBuff 命中时跳过整条规则，包括 onZero。
5. 主效果确定本次受益人并结算。默认达标时先记成功次数，再执行所选后继；启用 eventRule.chain 后，须等后继完成且事件写回成功才记次；后继逐项重新选人，不替换事件本来的 source 或 target。仅主效果成功可发本词条飘字和台词、提交 eventRule.write 或占成功互斥组。实际发生的少量回复保留。无 continuation 的旧列表仍按完成执行判定；想依据实得判胜时请显式声明分支或 checkOnly。

## 选择器

unit_count.selector 和定向效果的 target 分别配置。filtered_units 收窄 from 指定的一个基础选择器，不嵌套，不用于常驻场地范围或 explicit_units。可用 self、source、target、all_units、all_allies、all_enemies、nearby_allies、nearby_enemies。友方缺省含自己，附近按曼哈顿距离。无事件来源时，计数和筛选的 source 为空；旧的未筛选效果仍沿用原来源回退。原始 self/source/target 可引用事件单位，要限制存活请包一层 filtered_units。

|可选字段|判据|
|---|---|
|hpBelow|0 到 1 之间，允许 1；当前气血比例严格小于此值。|
|minMp / missingMp|非负内力下限，含等号；true 要求内力未满，false 要求已满。|
|requires / excludes|各一个[来源](mod-data-patching.md)，前者必须匹配，后者不得匹配。例如 `{"kind":"buff","id":"frost","level":2}`。可查 actor、battle、mark、talent、equipment、internal、external、buff。内功须装备、外功须有效；等级和招式沿用来源限制。此处不接受 relation 或 companion。|
|forItem|引用有使用效果的物品 ID。按施用者和受益人复查敌我、受用资格、代用特性、距离及冷却，不查持有量，不代为用药或扣款。|
|order / limit|缺省 battle 保留基础顺序。lowest_hp / lowest_mp 按气血 / 内力比例从低到高，同值保持原序。limit 是正整数，缺省全部。|

筛选只取存活者，各项同时成立，按战场单位 ID 去重，再排序和限人。统计符合条件的总人数时不要提前设 limit。技能的效果估算可用预计施放位置；实算使用当前站位。筛选不抽数，不锁定跨击次目标。

## 实得、失败与提示

沿用[主效果限制](battle-effect-phase-hook-design.md)：只放一个主效果。加气血、内力看实际回复总量，加怒看实际改变量的绝对值，施加或移除指定状态看成功数量。minimum 为正整数，默认 1。counter 和正整数 limit 必须成对。

|主效果结果|进入的后继|记成功 / 占组|
|---|---|---|
|没有进入主效果|无|否|
|实得 0（含空集、满血、满怒）|显式 onZero，否则沿用 onMiss|否|
|大于 0 但不足 minimum|onMiss|否|
|达到或超过 minimum|onSuccess|是|

三个列表共 1–8 项，不嵌套。仅需判定和记次时可写 `"continuation":{"checkOnly":true}`，不带后继。BeforeDefeated 的主效果以实际接管记 1 或 0，阈值只能为 1，仅允许成功段或只判定。失败时放行下一项，成功后其他防败候选停止。

带 eventRule 的实算 HookDecision 可查看 Window.Branch：Actual 是实得、Minimum 是门槛、Outcome 为 success / zero / miss、Recipients 为主效果选中的单位 ID（含实得为零的对象）。未执行主效果或无分支时 Branch 为空。防败主效果不使用定向选择器。零实得没有单列 onZero 时 Outcome 仍为 miss，可配合 Actual 区分。费用预览没有此轨迹。

[专项用例](../tests/Game.Tests/Battle/BattleConditionTests.cs) · [条件和选择器](../src/Game.Core/Battle/BattleConditions.cs) · [分支执行](../src/Game.Core/Battle/Engine/Hooks/BattleHookExecutor.cs)
