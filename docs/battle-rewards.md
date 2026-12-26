# 挑战奖励与可靠结算（battle.modes 1.11）

[挑战进度、战果与奖励展示](challenge-display.md)说明单场和整组统计、暂停恢复提示、预计与实发、日志回看及换档边界。

例如「星河试剑」：第六项借第五项的战场连打两关。首次通过解锁一项成就，前两次胜利各给银两、药草、经验和武学上限。即使第二次已封顶，仍走胜利分支并记第二胜。再赢只增加战绩。

## 写在哪里

定义入口的包、调用它的剧情包分别必选 `battle.modes` 1.11；剧情包必选 `story.flow` 1.0。saveImpact 至少 gameplay。在 [battle-modes.json](battle-modes.md) 的 entries 条目里写 rewards，与 option、series、statistics 同级。以下是可替换的奖励段：

```json
{
  "scope": "profile",
  "count": "win",
  "limit": 2,
  "grants": [
    {"kind":"silver","amount":40},
    {"kind":"experience","id":"leader","amount":6},
    {"kind":"skillCap","id":"逐浪式"},
    {"kind":"unlock","id":"star.path","first":true},
    {"kind":"item","id":"浅滩草","amount":2,"first":true},
    {"kind":"drop","pool":[{"item":"松风茶","weight":1},{"weight":3}]}
  ]
}
```

- 不写 rewards：沿用原来的逐场普通收益与随机顺序。写了就**替代**本入口各场普通经验、银两和掉落，不与普通奖励叠加。实际战斗消耗、击败记录、跨场携带仍单独处理。仅记录通过次数可写 `{"grants":[]}`。
- 单场正常胜利或整组最终 win 才生成一份收据。败退、超时、平局、认输、取消、暂停、回退和继续挑战本身都不发末关奖。[连战路由](battle-series.md)决定结束：win:end 可提前通关，lose:next 可继续挑战；是否最终获胜以终态为准。重试后胜利沿用挑战号，记录实际开场序号。
- 发起入口 ID、原 option 与 scope 共同区分战绩，和共用的战场、候选无关。scope 默认为 profile（同一档案的所有槽位）；save 跟随存档分支；round 跟随该分支当前周目。读较早的存档时 save、round 计数也随之回退。永久效果始终写入档案，跨档限次请用 profile。改入口、选项或 scope 视为更换账本。
- 每次成功都加一胜。limit 为正整数，省略表示不限；达到后不抽取、不发奖、不再计领奖次数。count 默认 win：额度内即便零增长也计次；gain：至少一条有正实得才计次。first:true 只在本作用域首次通过时参与，和首次有收益是两件事。show 默认 true，显示本次明细；false 时仍可查询。

## 奖励条目

grants 必填，最多 128 条。amount 为正整数，默认 1。先按顺序抽取所有可用池，再按条目顺序发放，后条看得到前条的变化。

|kind|填写方法与实得|
|---|---|
|silver|不填 id；增加银两。|
|experience|省略 id 或填 leader，给队伍第一人；best 需要在同一入口声明 [statistics](battle-statistics.md)，取整组最佳。最佳不是在队正式成员时实得 0，不转给其他人。走角色成长、修炼与共享规则，收据记直接接收者实例及本人的经验差额。|
|item|id 为已存在的物品，入背包。|
|drop|只填 pool，1～256 个候选，weight 为正整数，总和不超过 2147483647。按权重抽一个；不填 item 表示空奖，示例为四分之一出松风茶。填 item 可带 amount。每多一次独立抽取写一条 drop。|
|unlock|id 为无空白的档案成就键，建议加包前缀，数量 1。首次解锁记 1，已有记 0。|
|skillCap|id 必须唯一对应内功或外功。按结算当刻的周目、档案和绝对上限裁剪；独立修炼曲线的固定上限不会被暗中增加。增加的是可修炼上限，不会直接升招。|

## 读取与恢复

```text
battle_entry star.six
  result star_result
- win
  wins = battle_wins('star.six')
  claims = battle_claims('star.six')
  levels = battle_granted('star.six','skillCap','逐浪式')
- lose
  守剑人：暂且回去养伤吧。
- cancel
  守剑人：改日再会。
```

前两个查询需要已配置 rewards 的入口。第三个查询按入口、类型和 ID 合计本次实得：银两传空串，经验传实际人物实例 ID，物品分 item 与 drop。无对应行返回 0。下次战斗或读档后请用持久战绩；需要长期保留的剧情分支结果可在 win 中写入剧情变量。只读查询不开奖。不要把同一奖励再写进 win。

预览使用 BattleRewards.Preview 查看可发条目及未抽取的池。实发收据可按完整的末场引用 Find 并反复 Describe。胜利确认后先更新本次剧情的状态，再由最外层执行完成时联合提交自动档与档案。需要有可恢复的地图位置。发放或提交失败、剧情中断会回到执行检查点；日志已落盘而目标文件替换中断时按原内容补写。已提交的旧暂停点拒绝载入，应读结算后的存档。不能通过复制结果引用触发发奖。

暂停不开奖。更改入口奖励会改变带携带声明的关表校验值；不要在未完成的挑战中途更换配置。
