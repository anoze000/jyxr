# 连续战斗与挑战流程（battle.modes 1.8）

[挑战进度、战果与奖励展示](challenge-display.md)说明单场和整组统计、暂停恢复提示、预计与实发、日志回看及换档边界。

「听潮擂」演示三关连战。首关可以点名，第二关换战场，第三关回到原场地但使用另一套难度。全程归「第六项」，即使对手与第五项相同。只要把剧情写在最后的分支内，三连胜也只会执行一次通关剧情。

## 从单场开始

在 [battle-modes.json](battle-modes.md) 的入口上加 `series`。定义包和调用剧情包各自必选 `battle.modes` 1.8，剧情另需 `story.flow` 1.0，存档影响至少 gameplay。候选入口须具备 [deployment](battle-deployment.md)。以下示例另用 [state.scoped](battle-event-windows.md) 和 rules.windows 1.1，在 mod.json 中给本包声明 `{"key":"rounds","scope":"battle","type":"int","initial":0,"writer":"rule"}`。只用固定表时可以省掉 firstCountField、initialFields 和对应的状态声明。

```json
{
  "modes":[{"id":"tide.pair","parameters":{"deployment":{"duel":true,"required":["主角"]},"roundScaling":false}}],
  "entries":[
    {"id":"tide.six","mode":"tide.pair","option":"sixth","battle":"tide.sand",
     "parameters":{"initialFields":{"tidering:rounds":3}},
     "series":{"count":3,"firstCountField":"tidering:rounds","retries":1,"restoreOnRetry":true,"confirm":true,
       "stages":[{"entries":["tide.six","tide.five"],"lose":"retry"},
                 {"entries":["tide.five"],"lose":"retry"},
                 {"entries":["tide.keeper"]}]}},
    {"id":"tide.five","mode":"tide.pair","option":"fifth","battle":"tide.reef"},
    {"id":"tide.keeper","mode":"tide.pair","battle":"tide.sand","parameters":{"difficulty":"hard"}}
  ]
}
```

```text
# 听潮擂_三关
tide_start = 'tide.six'
battle_entry tide.six
  count 3
  select tide_start
  result tide_result
- win
  擂主：三关已过，请上座。
- lose
  擂主：今日到此为止，改日再来。
- surrender
  擂主：既已认输，就此收招。
- cancel
  擂主：擂台留着，随时再来。
旁白：你走下潮滩。
```

三个参数都可省略，缩进两格，各写一次。分支与战斗头对齐。

|参数|作用|
|---|---|
|count 表达式|在入场前求一次整数，替换表中的总关数。可引用任务变量。|
|select 表达式|在入场前求一次文本，指定首关候选**入口 ID**。省略或空串按表选择。越出候选范围直接报错。|
|result 变量名|指定一对文本变量：例中 tide_result 为最终结果，tide_result_ref 为一次结算的引用。开场前检查可写性与类型，结束后在分支前一次写完。省略则不写变量。|

连战必须有 win、lose、cancel。可选 timeout、draw、surrender；未写的特殊结果走 lose，结果变量保留真实小写结果。取消选人、资格不足、退出确认都走 cancel，引用清为空串。非取消的引用由本次挑战 ID 和最终开场序号组成，用于关联结果；单凭它不能领取奖励。只有整个挑战触发一次剧情开始与结果事件。原有 `battle` 和未声明 series 的 `battle_entry` 仍为单战，不解析名称中的数字。

## 场次表与余场

- stages 有 1～128 行。每行 entries 有 1～128 个候选。可引用自身的基础配置、同包或其他包的单场入口；不允许嵌套其他连战。用候选的场地、模式、布阵和局部参数，沿用发起者的入口与原选项。
- 一行可以重复到 count 次；多行按顺序走前 count 行。count 默认表长，须在 1～128 内，多行时不能超过表长。多候选按位置等概率，重复位置保留权重。每行首次到达时选择一次，重试、回退、单行重复均复用已选入口；显式指定或仅一个候选时不抽。每次重新建场仍按其自身规则生成阵容。
- firstCountField 可指向本包可写的 battle 整数字段。首场收到有效结果、关闭战斗域前，只认该场实际写入的最终值。声明的 initial 仅读可见；读值、询问能否写入、被拒写入和预览都不能延长挑战。候选入口的 initialFields 及正式规则写入均有效，即使写入值等于 initial。无写入或最终为 0 沿用原总数；正值替换总数，越界报错。3 覆盖 3 后依次剩 2、1、0。重试、第二场起和恢复时不再消费。若旧包依赖非零 initial 自动续场，请显式填 count 或首场 initialFields。
- win 默认 next，可改 end；lose、timeout、draw 默认 end，可选 next、retry、previous。next 进入下一关，表尾直接交回本次结果；end 立即交回。中途失败仍可继续的玩法用 lose: next。认输和取消总是停止。
- retries 为整组共享的重试及回退总预算，0～16，默认 0。retry 留在本关，previous 回上一关，首行禁止 previous。预算耗尽时交回触发该路径的战果。重试仍是原关，实际开场序号向前递增。每次开场都有新请求，旧选择、旧战场和迟到的结果不能推进。
- confirm 默认 false。为 true 时，续战、重试或退关前先询问玩家，退出不再选场。默认使用战后剩余资源，已倒下者不可出战。若希望必选人物在败退后重试，启用 restoreOnRetry：只对上一场倒下、再次实际出战的正式队员恢复上场入场生命。仅作用于 retry / previous，不重置物品、内力、怒气或冷却；取消不恢复。
- 默认按各场普通规则处理战斗收益。声明 [1.11 入口奖励](battle-rewards.md)后仅按终态胜利发放一次；需要[跨场携带与关间恢复](battle-carry.md)时显式声明 battle.modes 1.9。按档案计次也见 1.11。读档换代和终局使旧等待失效。

## 轮换挑战的必填参数

每轮几场和本次连打几场是两个数。例如一轮八场、每次只打一场；有资格出战后，先核对内容包常量，再计算取余和倍率。使用下列写法需在剧情所属包声明 data.constants 1.0，cycle.size 为 integer，cycle.base、cycle.step 为 number。这里用队伍非空演示入口；有轮换名单的包应先按本包资格排除已出战者。

```text
if friend_count < 1
  return
if not has_constant('cycle.size') or constant_is_null('cycle.size') or constant_int('cycle.size') <= 0
  守擂人：轮换场数无效。
  return
if not has_constant('cycle.base') or constant_is_null('cycle.base') or not has_constant('cycle.step') or constant_is_null('cycle.step')
  守擂人：轮换倍率参数不完整。
  return
```

把这段放在选场、抽取、挂临时倍率和 battle_entry 之前。缺增量即使在第一轮也返回；明确写 0 表示倍率不增加。已过层数 L、每轮 N 场时，场序 = L % N + 1，倍率 = 基础 + (L - L % N) / N × 增量。该公式和常量键由内容包选择。例中每次只打一场，不能把 N 传给连战 count。配置错误不应走重置逻辑。跨场需保存的已生效总数由关间暂停点保存，单纯申请不要作为已生效次数存进档案。
