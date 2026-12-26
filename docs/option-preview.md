# 选项预览与行动 · story.previews 1.0

普通选择与 flow_choose 共用。想让玩家悬停时看到“掌柜似乎有话要说”，只填一句话即可；想显示真实花费，就给按钮绑定行动，选择公开哪几项。二者可以合用。省略预览文件的包沿用[剧情选项](story-options.md)，不会自动扫描后续剧情或猜测潜在奖励。

## 最少配置

按 [story.options](story-options.md) 配好 game 按钮、普通选项行或动态菜单映射。剧情所属包在 mod.json 必选 story.previews、story.options、ui.buttons、ui.rich-text、ui.inspection 1.0，saveImpact 至少 gameplay。引用条件另必选 ui.conditions；动态菜单需要 story.flow；配方需要 data.tables。外包引用必须有直接依赖。按钮仍以 `[{"return":"selected"}]` 交回剧情。

例如包名 reedtea，data/story-previews.json 为数组，按按钮完整键绑定，作用于本包中使用该键的普通选择和动态菜单：

```json
[
  {
    "button":"reedtea:gossip",
    "show":{"note":"掌柜似乎有话要说。","delayMs":350}
  }
]
```

不写 action 时只提供说明，分支仍执行作者原有的剧情。没有 show 时不提供本功能的预览或通知。没有条目的按钮可以继续用原有 hint。一个按钮不能同时指定 hint 和本表条目，避免锁定说明与新提示互相遮挡。需要保留锁定文案时把文案移至 note 并加条件。

## 自动生成与高级文本并用

```json
[
  {
    "button":"reedtea:buy",
    "action":{
      "result":"tea_order","slots":1,
      "exchange":{
        "table":"reedtea.cake","quantity":1,
        "level":{"if":"reedtea:fair","then":1,"else":2},
        "once":"reedtea.cake.first"
      }
    },
    "show":{
      "visible":true,"cost":true,"requirement":true,"time":"reedtea:fair",
      "outcome":true,"note":{"text":"reedtea:details"},"delayMs":180
    }
  }
]
```

配方表第 1 级收 3 两，第 2 级收 5 两，产物为月饼。假如是熟客且有 12 两，提示会列出“付银 3 两、耗时 1 时辰、预计：获得 月饼 × 1”，再显示模板中的“熟客价。你有 12 两。”。身份变化时改用 5 两，隐藏时长；仍花 1 时辰。若按下后改价，松开不会成交，需重新选择。

### show 字段

|字段|填写方式|
|---|---|
|visible|整段开关。有 show 时默认 true；关闭后不显示任何预览。|
|reminders、delivery|[待办提醒](task-reminders.md)需要 ui.task-reminders 和 action。reminders 默认关闭，支持条件分支，并受 time 和整段可见性限制。指定 delivery 待办键才预估交付，普通行动省略。|
|cost、time、requirement、risk、outcome|默认分别为 false。依次开启费用与材料、时辰、不可办理原因、失败收益或无收益、成功收益或可成交产物。勾选没有数据的项目不会生成空行。|
|check|默认 hidden。可用 hidden、name、band、exact，分别为隐藏、名称、分档、精确。|
|note|原样短语，或 `{"text":"包名:模板键"}`，或 null。模板使用 [高级文本](reading-text.md) 的 game 上下文，可含动态变量、强调、分支、图标、词条与多语言回退。短语中的括号、标签等不作为指令执行。|
|placement|默认 hover 仅悬停；inline 在选项内展示；both 两处展示。长说明适合用悬浮面板。|
|delayMs、display|悬停延时 0～600000 毫秒，默认 500，0 立即。bubble 气泡或 panel 面板。T 查看并固定，Shift+T 点查，Esc 先收起说明。|

布尔项可填 true、false、具名条件键或嵌套 if/then/else；check、note 也接受分支。条件复用 [ui.conditions](reading-conditions.md) 的只读表达式和短路逻辑。装配时连未命中的分支也要合法。示例：

```json
{
  "visible":"reedtea:fair",
  "cost":{"if":"reedtea:fair","then":true,"else":false},
  "time":false,
  "check":{"if":"reedtea:fair","then":"band","else":"hidden"},
  "risk":false,
  "note":{"if":"reedtea:fair","then":{"text":"reedtea:details"},"else":null}
}
```

玩家可在有公开检定的页面切换“检定显示上限”，默认分档，与按主游戏保存的[阅读偏好](reading-preferences.md)同步。显示取作者和玩家两者较低者。行内与悬浮共用同一结果。自写短语或模板由作者决定内容，引擎不推断自然语言中的秘密；不想提前公布成功率时不要把数值手写进说明。启用[只读回看](reading-history.md)后，只保留当时公开的文字。日后提高显示上限也不会增加旧条目的信息。

## 行动、检定与实际收据

action 由引擎在确认时执行一次，之后才进入剧情分支。**同一费用、耗时、发奖或检定不要在剧情中再执行一遍。** 只想给已有剧情加说明时仅写 show.note。

1. 配方：exchange.table 引用已有配方，level 默认 1，quantity 默认 1，actor 可指定队伍实例，once 是可选的本档一次键。复用 [table_exchange](game-dsl-v3.md#分级表动态选择与结算) 的按批、按份与裁切规则。已办理、余额不足等会锁定选项，请给必选题留可用出口。部分可成交时显示实际数量。配方不能再叠加单独的 fee、check 或银两收益。
2. 普通行动：fee 是先付的银两，slots 是经过的时辰，均默认 0。check 可省略。successSilver、failureSilver 分别为成功和失败的银两收益，默认 0；失败也会扣费和耗时。费用、时辰、银两收益、配方等级及概率接受非负整数或条件分支，概率上限 100。固定条件失败时选项锁定，不能支付。
3. check.name 是公开名称，chance 是整数百分数，condition 是具名固定门槛，两者必须二选一。固定门槛只说明满足与否。概率为 0 或 100 时直接确定；其余确认时抽一次 0～99，小于 chance 成功。分档为必败、1～34 把握较低、35～69 把握一般、70～99 把握较大、必成。悬停、重排、查看、刷新和取消均不抽样。

```json
{
  "button":"reedtea:try",
  "action":{"result":"tea_guess","fee":1,"slots":2,
    "check":{"name":"辨药","chance":65},"successSilver":6,"failureSilver":0},
  "show":{"cost":true,"time":true,"check":{"if":"reedtea:fair","then":"exact","else":"band"},
    "outcome":true,"risk":"reedtea:fair","placement":"hover"}
}
```

result 为独立的剧情结果变量名。普通行动写 applied 或 failed，附 _silver（支出）、_gain（收入）、_slots。配方写 applied 或 partial，附 _count、_silver、_cost、_yield、_hp、_mp、_slots。实际通知只列已公开的当次收支与耗时。flow_choose 的 selected 和 _key 仍表示选了哪项，检定成功与否要另看行动结果。

```text
flow_choose('tea_pick','想试试哪一种？',['taste','stove'],['辨茶','借炉'])
if tea_pick == 'selected' and tea_pick_key == 'taste'
  if tea_guess == 'applied'
    掌柜：好眼力。
  else
    掌柜：再看一眼叶底。
```

取消、超时、换档不写行动收据，可能保留上一次值，因此先检查本次选项键。结果变量和后缀不能与菜单回执、只读输入、内建变量重名；正式扣费和取随机数前统一校验。除非交易成功，配方的一次键不会占用。确认时复核原对象、实付、堆栈修订、状态、时间与展示条件，改价需重新输入，原菜单超时继续计时。
