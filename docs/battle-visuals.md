# 战斗外观与技能特效 · ui.battle.visuals 1.0

提供 `data/battle-visuals.json` 的包须在 capabilities 中必选 `{"id":"ui.battle.visuals","minVersion":"1.0"}`。提供[方向帧索引](media-index.md)的包另行必选 media.index 1.0。单纯改画面可以使用 saveImpact 为 none。图片放在 assets/art，挂载的原有动画库仍由资源系统解析。

```json
[
  {"actor":"hero","pose":"idle","key":"lantern","action":"glow","y":-48},
  {"actor":"hero","buff":"mist","priority":10,"pose":"idle","key":"wisp","action":"hover","y":-48},
  {"kind":"external","skill":"gust","moment":"impact","anchor":"cells","key":"wind","action":"ring","layer":-12}
]
```

把人物、状态、技能与帧组替换为实际 ID。一个包提供 1–512 项。每行选一种用途：

|用途|字段与取值|
|---|---|
|人物|actor 是人物定义 ID。pose 取 idle 待机、move 移动、attack 出招、hit 受击。前两种循环，后两种播一次回待机。|
|变身|人物行增加 buff 指定生效状态，可写整数 priority。每种变身必有 idle，同形态各动作优先级一致。当前有效状态中优先级高者胜，同值按状态 ID 序数升序。缺动作保持变身待机。状态失效后按剩余状态重选，全解除后恢复基础外观。|
|技能|kind 为 external、internal、form、special 或 legend，skill 按实际施放种类和 ID 匹配。moment 取 cast 出招、impact 命中演出、finish 收招。anchor 取 caster 施术者当前位置、cells 每个不同作用格一次、board 棋盘中央。特效叠加在现有演出上，不等待其播完才结算。|

**方向与坐标**：key 和 action 对应 media-index.json 中 frames 的键和动作。direction 默认 facing 随人物或施术者，亦可固定 left 或 right。先取所需方向，再水平镜像反向图；mirror 为 false 时必须备齐所需方向。每帧按 ms 计时。位置为锚点加整段 x、y（各 ±4096 像素）和逐帧 x、y；右、下为正。镜像同时反转合计横向偏移。图片中心对齐锚点，layer 范围 -16～8，角色父层 10、技能父层 20；技能填 -12 可放在普通人物身后。

**缺图和覆盖**：每帧先查索引的备用图，空位保留时长并沿用上一张图，首帧缺图借本段第一张可用图。整向缺图时尝试镜像，整段不可用时角色回退原动画、技能跳过附加层。必需序列仍按索引规则拒绝装配。人物按 actor、pose、buff 判重，技能按 kind、skill、moment、anchor、layer 判重。同包重复拒绝，跨包后项整条替换，加载报告 History 的类别为 visual。未绑定动作仍可用原动画库。

**时点**：只消费已提交的动作和结算格。范围悬停、技能预测和重复重绘不启动施放。位置回滚依据原移动规则；死亡、复起换代、读档、切场与节点离树使旧帧失效。模板只描述画面，不可扣血、触发下一击或推进剧情。
