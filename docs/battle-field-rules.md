# 战场临时规则与动态增援（battle.modes 1.3）

在 [模式或入口](battle-modes.md) 的 `parameters` 下填写 `field`。类别是整块继承或替换，不逐行拼接。最终入口须有 [deployment](battle-deployment.md)（可用空对象）。定义、继承、绑定和剧情调用所在包各自必选 `battle.modes` 1.3，剧情另需 `story.flow`。不声明 field 的入口沿用原先的建场与时间轴。

## 示例

示例中的人物和技能 ID 由内容包提供，地图需有一个标为 boss 的随机位。主角入场增加生命上限；首领首次跌破半血时召集援军，恢复后可以再呼叫一次。每次按顺序找空位。首领倒下后撤销告急期间的加成和禁用。

```json
{
  "modes": [{
    "id":"peak.guard",
    "parameters":{
      "roundScaling":false,
      "deployment":{"excludedPositions":[{"x":6,"y":2}]},
      "encounter":{"slots":["captain"],"pools":{"captain":{"templates":[{"id":"竹甲卫"}]}}},
      "field":{
        "initial":"巡守",
        "always":[{"target":"member:主角","stats":{"max_hp":40}}],
        "phases":{
          "巡守":[],
          "告急":[{"target":"team:2","stats":{"max_mp":12},"disabledSources":["回澜掌"]}],
          "撤阵":[]
        },
        "events":[
          {"id":"鸣笛","when":"belowHp","watch":"boss","value":5000,"limit":2,"to":"告急",
           "reinforcements":[{"template":"守阁人","team":2,"positions":[
             {"x":8,"y":1},{"x":6,"y":2},{"x":7,"y":2},{"x":7,"y":3}]}]},
          {"id":"换哨","when":"tick","value":40,"from":"巡守",
           "reinforcements":[{"template":"巡岸人","team":2,"positions":[{"x":9,"y":0},{"x":9,"y":3}]}]},
          {"id":"收旗","when":"defeated","watch":"boss","to":"撤阵"}
        ]
      }
    }
  }],
  "entries":[{"id":"peak.pass","mode":"peak.guard","battle":"peak.ridge"}]
}
```

## 修正对象和来源

- `initial` 必须是 `phases` 的键。阶段内填修正数组，空阶段用 `[]`。先装配 `always`，再叠加当前阶段。阶段切换整组重算；换阵营时立即重新匹配。重入同阶段不会叠出第二份。
- `target` 可用 `all`、`team:1`、`team:2`、`member:实例键`（建场时的队伍成员）、`character:模板键`（包括同模板的所有援军）、`boss`（[随机阵容](battle-encounters.md) 的首领位，按生成单位追踪）。后面三种也可作 `watch`。模板和技能在装配时校验；未上阵成员不匹配。首领必须配置 encounter 和首领位。
- `stats` 是属性整数增量，同一属性求和，作用在人物投影之后、战中上限变化之前。修正后的生命上限最低 1，其余最低 0，最高为 32 位整数上限。只提高上限不会补血或补内；下调会收敛当前值。可在属性明细中查看 battle.field。结算按永久上限回写，关闭场次时解除本场来源，人物成长单独保留。
- `disabledSkills` 精确禁技能键（包括子招和奥义），`disabledSources` 按母招键禁整组。不同来源按并集处理。手动、AI 和提交共用资格检查；被禁奥义先移出抽选。撤销时保留其他来源的封禁。修正行至少填一项。

## 触发和顺序

|when|参数|时点|
|---|---|---|
|start|不填 watch、value；只一次|初始阶段装好后，开战钩子之前|
|tick|value 为正整数，不填 watch|每经过 value 个战斗时间刻，在该刻状态、冷却和行动条推进后检查；不是现实秒数|
|belowHp|watch、value 取 1～10000|存活人物从不低于阈值变为严格低于阈值。5000 表示 50%|
|defeated|watch，不填 value|从存活变为结算后仍倒下；同批复起不触发|

每个事件有唯一的 `id`，至少填 `to`（目标阶段）或非空 `reinforcements`（援军列表）。可用 `from` 限定当前阶段。每场 `limit` 默认 1，可设 1～64；计的是事件执行次数，多人同批跨线同一事件只算一次。定时点未满足 from 不计次，下个周期再判；血线重新越过才再判。入场已有伤势、换阶段导致的上限变化、新援自带的血量都仅作为下一次的比较起点。

行动指令在最外层成功结算后检查，伤害、保命、复起取最终状态；按同一份观测结果依声明次序执行，先检查 from，再换阶段，再按列表增援。前项可以开启后项要求的阶段，但不能追溯或递归触发。拒绝的指令不提交事件，时间轴已推进的刻数独立生效。确定性预览使用独立的阶段、计数、人员及装备编号，沿用 [预览范围](battle-guard-forecast.md)，不预支实战结果。

## 援军与退场

每行指定 `template`、`team`（1 或 2）、有序 `positions` 和可选 `facing`（0 左、1 右，默认 1 队朝右、2 队朝左）。候选格在 11×4 棋盘内且不得重复，每人到达时跳过禁格、不可通行格和存活占位；无格或冷却时钟冲突时记录拒绝，已发生的事件照计，不自动补发。新援使用模板初值、独立人物和装备，行动条从零开始，接受当前战场规则。中途到达不重跑全场开战钩子，不额外抽模板或随机天赋。友军不会自动加入永久队伍或分走成员奖励。

场次释放时撤销战场修正、阶段与限次。阶段切换不清除已到达的援军。战场日志报告触发、换阶段、入场及拒绝；事件执行完毕再由既有流程判定胜负。尚未到时的增援不延长已结束的战斗。
