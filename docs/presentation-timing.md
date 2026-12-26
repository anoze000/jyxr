# 演出时序、输入和跳过 · ui.presentation.timing 1.0

在提供时序配置的包中必选 `{"id":"ui.presentation.timing","minVersion":"1.0"}`。文件为 `data/presentation-timing.json`，一个对象。纯表现包可声明 saveImpact none。每个包独立验证，后包整表替换并报告来源 timing/default；省略字段使用引擎默认值。以下示例启用战斗空格跳过，并稍微缩短横风等技能的演出：

```json
{"allowBattleSkip":true,"skillNameMs":80,"impactMs":460,"feedbackMs":80,"floatSpacingMs":240}
```

|字段|默认|含义与范围|
|---|---:|---|
|allowBattleSkip|false|战斗移动、撤回、技能和休息演出中可按一次空格跳过当前动作。按住产生的重复键不生效。|
|moveStepMs|300|每格耗时 0–5000，0 直接到终点。|
|skillNameMs、impactMs|100、800|从起手计算的两个时点，均为 0–10000，技能名不能晚于命中。奥义开场单独等待。|
|feedbackMs|100|从命中开始到实算反馈的延迟，0–5000。与各落点动画并行，均完成后继续位移与收招。|
|restMs|200|休息演出 0–5000。|
|floatStartMs、floatSpacingMs|100、400|每人一列浮字，首条等待 0–5000，后续间隔 1–5000；显示时取当前位置。|
|speechMs|2000|战斗发言持续 1–30000，后一句替换上句。|
|dialogueCps|36|对白逐字时每秒 1–500 字，沿用玩家逐字开关。|
|autoPageMs|0|对白整页显示后自动推进（[文字动效](reading-motion.md)开启时先等本页渐显结束），0 关闭，100–60000 开启。对选项无效。|

时间为场景毫秒，战斗加速沿用当前倍率。单次跳过保留这次已经结算的日志和位移终点，清除棋盘临时特效、浮字、发言和该棋盘绑定短音。菜单、投降确认和结算需要自己的输入。等待过程中操作不会在下一回合补发。同一技能结果重复交付只演一次，不同施放依次播放。新生命不接收旧浮字，换档、切场和离树会取消旧演出。

对白点击先显示本页全文，再翻页或结束；按 Ctrl 快进，跳过按钮可连续跳过对白，抵达选项停止。取消和超时只结束所属请求。选项必须由玩家决定，时序表没有选择、扣费、发奖或重算战斗的字段。

[战斗运行时](battle-runtime-architecture.md) · [人物动作](battle-visuals.md) · [声音绑定](sound-bindings.md)
