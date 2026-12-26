# 特殊胜负条件与战斗终止（battle.modes 1.4）

在[模式或入口](battle-modes.md)的 parameters 中填 `objectives`，最终入口还须有 [deployment](battle-deployment.md)。子模式或入口不写时继承，显式填写则整块替换。定义、继承、绑定和调用剧情的包各自必选 battle.modes 1.4；剧情包还需 story.flow。未配置的战斗沿用原版判果。

## 示例：守关与限时演练

下面两个入口共用同一地图、队伍和增援。地图有一个队伍出战位、一个标为 boss 的随机位。第一个入口中，主角倒下或敌方站上关口时失败；若同击击败首领则仍以守关失败为准。想让首领退场优先，可把 chief 的 priority 改为 40。第二个入口只演示第三刻换防、验人数和超时的先后次序。

```json
{
  "modes": [{
    "id":"pass.watch",
    "parameters":{
      "roundScaling":false,
      "deployment":{"required":["主角"]},
      "encounter":{"slots":["captain"],"pools":{"captain":{"templates":[{"id":"竹甲卫"}]}}},
      "field":{
        "initial":"守城","phases":{"守城":[],"交锋":[]},
        "events":[{"id":"换防","when":"tick","value":3,"to":"交锋",
          "reinforcements":[{"template":"守阁人","team":2,"positions":[{"x":7,"y":2}]}]}]
      },
      "objectives":{
        "surrender":"lose",
        "rules":[
          {"id":"breach","reason":"守关失败","priority":30,"result":"lose","any":[
            {"kind":"defeated","target":"member:主角"},
            {"kind":"occupy","target":"team:2","positions":[{"x":0,"y":1},{"x":0,"y":2}]}]},
          {"id":"chief","reason":"敌将退场","priority":20,"result":"win","all":[
            {"kind":"defeated","target":"boss"}]},
          {"id":"hold","reason":"守满三回合","priority":10,"result":"win","all":[
            {"kind":"rounds","value":3},{"kind":"alive","target":"member:主角"}]},
          {"id":"truce","reason":"双方各退一步","result":"draw","all":[
            {"kind":"actions","value":12},{"kind":"count","target":"team:2","min":2}]}
        ]
      }
    }
  }],
  "entries":[
    {"id":"pass.keep","mode":"pass.watch","battle":"pass.ridge"},
    {"id":"pass.clock","mode":"pass.watch","battle":"pass.ridge","parameters":{
      "objectives":{"surrender":"disabled","rules":[
        {"id":"bell","result":"timeout","reason":"交锋时限已到","all":[
          {"kind":"ticks","value":3},{"kind":"phase","target":"交锋"},
          {"kind":"count","target":"team:2","min":2}]}
      ]}}}
  ]
}
```

## 条件与顺序

- rules 至少一条。每条有唯一 id、result、非空的 all（全部满足）或 any（任一满足），两者只用一种。混合条件可写成多条同结果的规则。reason 是结算文案，缺省显示 id。
- priority 为整数，默认 0，大者先判，相同时按书写顺序。每次先结算伤害、保命、复起和 [战场事件](battle-field-rules.md)，再取第一个匹配结果。都不匹配时，剩一方存活即该方赢，双方全倒即平局。未到时的增援不拖延终局。
- at 默认 any，可限定为 start（开战钩子之后）、tick（每个战斗时间刻结束）、actionStart（行动就绪）、move（主动移动成功）、actionEnd（行动结束，包括被跳过）。默认每个上述边界都检查。位移效果在所属指令结算完后判断。若希望能撤回走位再决定是否占领，请限定 actionEnd。
- 移动、开始行动、无效指令和预览不增加完成行动数。时间轴快进逐刻检查，到达截止刻时先完成该刻状态、冷却、行动条和增援，再裁定；不会把截止刻后才开始的行动算进去。若希望最后一次行动能够击败首领，使用 actions 配合 actionEnd，给击败规则更高优先级。

|kind|字段|成立时机|
|---|---|---|
|ticks|value 正整数|战斗累计时间刻达到阈值，不受画面速度影响|
|rounds|value 正整数|按现有时间轴，50 刻完成一回合|
|actions|value 正整数|全场双方合计完成指定行动数|
|alive / defeated|target|至少一个匹配单位仍存活 / 最终倒下。未出场不算倒下|
|count|target、min 或 max，闭区间|当前存活数在范围内，含即时增援|
|occupy|target、positions|至少一名匹配的存活单位在任一指定格，坐标从 0 起，11×4|
|phase|target|当前战场阶段键与 target 相同|

单位选择沿用战场规则：all、team:1、team:2、member:成员实例键、character:模板键、boss（依据 encounter 首领位，改名不影响）。需要保护某名必上场成员时，同时用 deployment.required 或 bindings 固定出战。多个同模板人物中只要有一个倒下，defeated 就成立；判断全灭请用 count 的 max:0，注意未出现也为零。

## 结果与剧情

结果为 win、lose、draw 或 timeout。surrender 可设 lose（默认）、draw 或 disabled。认输只在未终止且没有命令正在结算时生效。每场只记录一次最终结果、规则键、原因、检查时点、阶段、时间刻和已结束行动数。结算后无法再移动、回退、出招或通过认输改判；演出完成再展示结果。

```text
# 鸣沙关_守关
battle_entry pass.keep
- win
  旁白：守军举火报捷。
- lose
  旁白：关门失守，撤往山后。
- draw
  旁白：两军鸣金，各自休整。
- surrender
  旁白：你交出令牌，退出关口。
- cancel
  旁白：重新整队，暂不开战。

# 鸣沙关_鸣钟
battle_entry pass.clock
- win
  旁白：钟响前已退敌。
- lose
  旁白：未能守住。
- timeout
  旁白：钟声响起，演练结束。
- cancel
  旁白：演练取消。
```

认输优先进入可选的 - surrender；若未写则按实际结果分流。draw 和 timeout 各自未写时回到 lose。- cancel 只用于未建场的选人取消或建场拒绝。只有我方胜利允许按普通战斗结算胜利奖励。原版普通 battle 继续使用既有分支。
