# AI 行动候选与目标选择（battle.modes 1.6）

在[模式或入口](battle-modes.md)的 `parameters` 中填写 `candidates`。定义、继承、绑定和调用此入口的剧情包各自必选 `battle.modes` 1.6，入口需要 [deployment](battle-deployment.md)，剧情另需 `story.flow`。未声明时沿用普通 AI 的候选和原有随机支援路径。写空对象会启用新规则。

## 例子：允许用浅滩草，或者保留药材

```json
{
  "modes":[{
    "id":"clinic.base",
    "parameters":{
      "roundScaling":false,
      "deployment":{"required":["主角"]},
      "encounter":{"slots":["visitor"],"pools":{"visitor":{"templates":[{"id":"守阁人"}]}}},
      "candidates":{"items":["浅滩草"],"fallback":"moveRest"}
    }
  }],
  "entries":[
    {"id":"clinic.aid","mode":"clinic.base","battle":"clinic.yard"},
    {"id":"clinic.reserve","mode":"clinic.base","battle":"clinic.yard",
      "parameters":{"candidates":{"fallback":"moveRest"}}}
  ]
}
```

两个入口共用战场。进入 clinic.aid 后，如果主角受伤、背包有浅滩草且可以用药，托管时会把治疗列为选择之一。进入 clinic.reserve 后不再自动用药。入口按整块替换，省略整块才继承。地图和台词另在示例中提供。

|字段|缺省|用法|
|---|---|---|
|move|true|允许选择可达落点。设为 false 时只看脚下，已移动者重选也只能留在当前格。|
|ordinary|true|本人可选的普通武学和招式，包括本人内外功的可用招式。|
|borrowed|true|借来的武学及其招式；保留出借者和来源实例，撤回后不能沿用旧计划。|
|special|true|进攻特技。|
|support|true|支援特技，包括有效治疗、增益和可复起对象；和攻击一起比较。|
|items|空数组|允许自动使用的战斗消耗品 ID，每个只写一次。支持生命、内力、怒气、加状态和解毒，不支持剧情、学习或装备等物品效果。|
|fallback|rest|没有可用主行动时，rest 原地休息，moveRest 在可达格选位后休息（要求 move），end 直接结束且不获得休息回复。|

这些开关约束本场双方的自动行动。[控制权](battle-control.md)决定谁行动，手动菜单仍用原有规则。仅休息型固定原地休息；仅攻击型不选支援或物品；修炼型仍按可成长技能筛选。只有实际出战且仍在玩家队的队员可动用背包。敌人、临时友军和倒戈者不能使用玩家物品。药品要给队友，仍须具备可对友使用的能力，并满足射程、对象限制和接受者冷却。范围药可选空中心，按实际覆盖对象检查。

## 一次选择的边界

1. 按可达格投影行动者，起点腾空。校验技能来源、禁招、内力、怒气、次数及冷却，按射程、视线、中心占用、范围、阵营和效果选择器确定实际对象。不可用、无有效对象或没有正向支援收益的候选跳过；单纯补血不对满血者用。
2. 沿用现有估值比较有效行动，支援与药品按可能恢复的缺口等评估。候选是“可以选择”，不保证一定优先。预选不消耗药品、技能次数或实战随机。技能估算不代替实际命中、奥义、抵抗和连锁结算。
3. 移动前、到位后核实同一场次、行动、控制权、施放来源、目标对象与生命代次、队别、物品堆及版本。失效时重新选择一次，已走过的路不再走。移动被拒或提交失败时原地执行回退，moveRest 此时原地休息。切为手动则交还玩家，终局或场次释放则停止。
4. 只在实际使用成功后按物品自身的 consumeOnUse 规则扣物，一次范围用药只结算一份。实际施招仍由引擎结算费用。未新增存档字段或剧情指令。

要指定伤害权重、借招倍率、移动偏好或首领阶段策略，见 [battle.modes 1.7](battle-strategy.md)。
