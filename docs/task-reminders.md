# 待办、期限与行动提醒 · ui.task-reminders 1.0

把任务写进剧情，再按阶段决定要向玩家公开什么。地图显示最急的一条，日志提供可翻页的待办列表。行动前可以选用临时说明，长文也能嵌入任务进度。没有声明的任务不进列表。

## 子时送信

在 mod.json 的 capabilities 中必选 ui.task-reminders 1.0、[ui.rich-text](reading-text.md) 1.0 和 [story.flow](game-dsl-v3.md)；saveImpact 至少 gameplay。旧式任务可沿用 story.flow 1.0。以下例子传入第七个参数，需要 story.flow 1.2。包名 courier。

```text
# courier_accept
task_wait('courier.letter','west','courier_handed',1,'courier_lost',0,false)

# courier_handover
task_resume('courier.letter','west','courier_result',task_revision('courier.letter'))

# courier_handed
courier_received = true

# courier_lost
courier_missed = true
```

从亥时起算，期限一个时辰。第七个参数 expireAtDeadline 默认 true，即必须在子时前交付；false 表示子时仍可交付，到丑时才逾期。预览、task_ready、认领、存读档和到期处理共用这个约定。没有期限时省略该参数。退信后重接要把第六个参数改为已关闭的轮次。不要把交付写在 task_wait 下一行。

在 data/reading-texts.json 定义公开文字：

```json
[
  {"id":"letter","contexts":["game"],"fallback":"送信","parts":["送青羽信"]},
  {"id":"west","contexts":["game"],"fallback":"前往西岸","parts":["去西岸旧亭找收信人。"]}
]
```

在 data/task-reminders.json 声明对应的待办：

```json
[{"id":"letter","task":"courier.letter","stage":"west","target":"courier_handed",
  "title":"courier:letter","detail":"courier:west","priority":10,"urgentSlots":2}]
```

|字段|作用|
|---|---|
|id|包内稳定键，完整引用为 courier:letter。每包 1～256 条。|
|task、stage、target|精确匹配任务键、阶段和续接剧情段。三者组合唯一，target 由提供续接段的包声明。仅 waiting 且未到期才展示。|
|title、detail|标题必填，详情可选，引用 game 模板。显示公开文字。无法公开标题则整项隐藏；不能公开详情则省去详情。|
|visible|省略为 true。可用布尔值、条件键或 if/then/else。动态条件需 ui.conditions。公开条件使用会话事实，不依赖某次选择的临时参数。|
|priority|整数或条件分支，默认 0，越大越靠前。|
|urgentSlots|非负整数，默认 2。剩余时辰小于或等于它即紧急。|
|map、location|可选，成对填写实际地图、地点 ID，指定在哪里预估交付。|
|deliverySlots|非负整数，默认 0。抵达并完成基础操作后，剧情到 task_resume 前另需的时辰。仅用于预估，实际耗时须由剧情落实。|

紧急在前，随后是一般限时、无期限；同组先比截止时刻，再比优先级，最后按完整稳定键升序。日志选择跟随同一任务轮次。任务撤销、到期、交付、换档后旧提醒失效。查看不触发到期处理，不重抽地点事件，不记入存档日志。

## 行动前的提醒

在 [story-previews.json](option-preview.md) 对应条目的 show 内加入下列字段。选项所属包必选 ui.task-reminders。前提是已有 action 并配置了真实的 slots。

```json
{"time":true,"reminders":true,"delivery":"courier:letter","placement":"both"}
```

- reminders 默认关，可写条件键或嵌套分支。整段可见、time 允许、耗时为正、行动可办理且提醒公开时才显示。沿用悬停、行内或两者同时。delivery 必须指向本包或直接依赖中的待办。
- 普通喝茶、休息只写 reminders，不填 delivery。提示行动结束时是否逾期；不会把它算成交信。配置 delivery 才把行动结束当作抵达，另加 deliverySlots 估计交付。预览优先报告有逾期风险的一项。限时待办的提醒不会替作者禁用选项。
- 地点说明从地图交互预估取移动时间和一个时辰的基础操作。指定地点才算交付，其他地点只检查办完是否逾期。不要把基础操作再计入 deliverySlots。
- 确认选项后引擎依照 F68 只扣一次 action.slots；交付仍要在对应分支调用 task_resume。引擎不会根据提示自动领取奖励或推断后续剧情。若跨区还有额外路程，作者须提供相应预估。

## 嵌入案卷

在 [game 长文](reading-documents.md)的 blocks 中加入以下段落，文卷所属包也要必选 ui.task-reminders：

```json
{"id":"progress","kind":"reminder","reminder":"courier:letter"}
```

该段可加 visible、after，仍受任务自身公开条件限制。未接、保密、过期或退信时整段隐藏。变化只更新对应段落，关闭文卷不提交任务。标题和只读回看不查询实时待办。

提醒所属包同时必选 ui.inspection 1.0 时，江湖日志的公开待办行可[悬浮和点查](reading-inspection.md)。标题使用当下公开的任务名，正文跟随同一轮次的说明与期限。查看不推进时间、不代办任务；撤回或重接后旧卡失效。
