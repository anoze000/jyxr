# 手动、自动与托管控制权（battle.modes 1.5）

[模式或入口](battle-modes.md)的 parameters 可以声明 control。定义、继承、绑定和调用剧情的包须各自必选 battle.modes 1.5；最终入口需要 [deployment](battle-deployment.md)，剧情另需 story.flow。子模式、入口可以整块替换，未填继承。未启用时保留原有队别、自动偏好、行动量和 AI 策略。

## 渡口护送

示例使用原版模板，地图需含队伍位、名为竹甲卫的模板单位和一个随机敌人位。靠岸时必须亲自操作主角；起航后可以托管。若主角有封穴状态，第一条规则优先，改由电脑控制。护送对象全程自行行动。

```json
{
  "modes":[{
    "id":"escort.base",
    "parameters":{
      "roundScaling":false,
      "deployment":{"required":["主角"]},
      "encounter":{"slots":["raider"],"pools":{"raider":{"templates":[{"id":"守阁人"}]}}},
      "field":{"initial":"靠岸","phases":{"靠岸":[],"起航":[]},
        "events":[{"id":"开船","when":"tick","value":50,"to":"起航"}]},
      "control":{
        "handoff":"selection","onTakeover":"rollback","waitFrame":true,
        "overrides":[
          {"target":"member:主角","buff":"封穴","owner":"auto"},
          {"target":"member:主角","phase":"靠岸","owner":"manual"},
          {"target":"character:竹甲卫","owner":"auto"}
        ],
        "gauge":{"target":"member:主角","mode":"carry","buff":"神行","unless":["晕眩"]}
      }
    }
  }],
  "entries":[
    {"id":"escort.cross","mode":"escort.base","battle":"escort.ferry"},
    {"id":"escort.turn","mode":"escort.base","battle":"escort.ferry","parameters":{
      "control":{"handoff":"nextAction","overrides":[{"target":"character:竹甲卫","owner":"auto"}]}
    }}
  ]
}
```

## 作者可控项

|配置|行为|
|---|---|
|handoff: selection（默认）|选移动、选招、选物和选目标时可交接。移动期间只记录偏好，停步后重新检查。|
|handoff: nextAction|本次行动沿用开始时的自动偏好，设置变更从下个行动生效。强制条件仍按实际状态检查。|
|onTakeover: rollback（默认）|手动交托管时尝试一次回到原格、恢复朝向和移动量。原格阻塞时保留真实落点。|
|onTakeover: stay|托管从实际落点继续，已经走过就不安排第二段移动。|
|waitFrame: true|新决策先等一帧，在实际算招前重查行动者。默认 false；不增加战斗时间刻。|
|overrides|第一条匹配的 owner 生效。可填 manual 或 auto。强制控制不写入玩家的自动偏好，敌方始终由电脑控制。|
|gauge|可选行动量处理，规则见下。|

target 使用 [战场选择器](battle-field-rules.md)：all、team:1、team:2、member:正式成员实例键、character:模板键、boss。可选 buff 限定有效战斗状态，phase 限定当前战场阶段；一起填时须同时满足。boss 需要首领随机位和 encounter。相同目标、状态和阶段不重复声明。没有命中的我方单位使用玩家偏好。

行动量默认在行动结束扣 100。配置 gauge 后，仅对目标生效：clear 归零；carry 和 ready 需指定 buff，若行动结束结算前仍有该状态且没有 unless 列出的阻断状态，carry 保留扣除后的余量（0～100），ready 直接设 100；不满足条件归零。判断使用状态而非同名天赋。ready 会使人立即再次具备行动资格，应为状态设置合适的持续时间。跳过行动仍按原有跳过规则。

## 交接边界

- 手动移动中打开又关闭托管：按最后的偏好停在当前格，继续手动选择。选择原地不动也进入选招，不产生撤步。
- 电脑移动中取消托管：保留已完成的移动，由玩家接着选招。若再开启，旧计划失效，从实际落点重新决定。行动者、生命代次、场次、阵营、阶段或原目标变化均需复核。
- 物品面板关闭后，若控制权已交接，过期选择不能扣物。主行动已经提交时，切换偏好不会重新施放、撤费或重扣。终局和认输优先于继续行动。
- 电脑仍使用现有选招和评分。此处只配置谁行动、何时交接；候选和策略见后续 F43、F44。
