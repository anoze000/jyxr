# 自定义信息面板 · ui.panels 1.0

在本包 `mod.json` 的 capabilities 中加入 `{"id":"ui.panels","minVersion":"1.0"}`，纯展示可用 `"saveImpact":"none"`。本包须必选；无需同时声明 text.templates。未提供页面时沿用对应的原入口。每个已启用的页面自动增加一个查看入口；地图直接替换悬停正文。

在 `data/info-panels.json` 中提供数组。例如：

```json
[
  {"page":"character","key":"friends","list":"relations","relation":"ally","text":"同行 · {name}","detail":"{owner} 与 {name} 结伴同行。"},
  {"page":"character","key":"strength","text":"臂力 {stat.Bili}","detail":"基础 {base.Bili}，现值 {stat.Bili}。\n{sources.Bili}"},
  {"page":"character","key":"skills","list":"skills","when":"active","sort":"level","order":5,"text":"{name} {level}级","detail":"{source} · {sourceId}"},
  {"page":"journal","key":"route","list":"journal","sort":"reverse","text":"第 {number} 条","detail":"{time}\n{entry}"}
]
```

**一条配置如何变成多行**：page 确定入口，list 确定每行代表的对象。默认 self。先按 order 升序排各组（默认 0，同值保留装配次序），再在组内按 sort 排列：natural、reverse，人物/装备/技能列表还可按 name（序数升序）或 level（高到低），同值保留原顺序。when 仅接受下表条件名或前置 ! 取反；逐对象筛选。text 是列表标题，detail 是右侧正文，默认显示完整标题。每页五行，过长可滚动阅读详情。

|page 与入口|list 可选值|每个对象的可读字段|条件|
|---|---|---|---|
|character 人物详览|self；equipment 穿戴；skills 技能|人物：name、id、package、level、experience、points、hp、maxHp、mp、maxMp、hpPercent、equipmentCount、skillCount、stat.Bili、base.Bili、sources.Bili|inBattle、hasEquipment、hasSkills|
|character 人物详览|relations 本人指向的当前队友，须显式写 relation|name、id、level（对方），owner（本人显示名）|无|
|character 人物详览|talents 已解锁和候选，按人物实例及天赋 ID 区分，重复只列一次|name、id、owner、points（天赋点数）、description；支持按名称排序，不支持按等级|unlocked（已解锁），!unlocked（候选）|
|item 背包普通物品 → 来源详览|self，不含装备|name、id、quantity、description、package|无|
|equipment 背包装备或已穿戴装备详情 → 来源详览|self|装备：name、id、package、level、owner、instance、quantity、slot、rank、affixes、practice、grant、grantLevel、source、description|equipped、single、enhanced、grantsSkill|
|skill 技能详情 → 来源详览|self|技能：name、id、package、level、owner、kind、source、sourceId、experience、baseMp、rageCost、cooldown、description|active、borrowed、granted、derived|
|journal 江湖日志 → 行程详览|self；journal 日志；party 正式成员；bag 背包装备|行程：entries，日志行另有 entry、number、time|hasEntries、hasParty|
|map 地图提示|self，无详情|name、id、package、description、event、slots、hours、travel|available、hasTravel、hasDescription|

- 人物关系按当前成员顺序列出。relation 填关系标识（1～80 字符，无首尾空白和控制字符），只在 relations 行有效。示例只查询本人 → 队友的 ally 关系，不推定对称性、不罗列其他关系或后备人员；没有命中时不生成该行。切人或成员离队后按当前实例重新判断。同一关系可以有多种显示方式，各自使用独立行键。
- 列表行按对象对应的字段和条件填写。例如 journal 的 bag 使用装备字段，party 使用人物字段。除天赋与关系列表外还可读 map（当前地图名）、date、silver、members。条件也可写成 `{active|已启用|未启用}`。沿用[动态说明](rule-text.md)的单遍纯文本、地区回退、字形检查和长度限制；locales 和 detailLocales 分别翻译标题与详情。缺字段值显示“—”；无法显示的标题跳过，详情回退标题。模板无命令执行权。
- 属性后缀是 StatType 的准确名称。sources 按属性报告展示真实来源和前后值，合并的词条桶不分摊到单件。package 是最终装配中定义及补丁涉及的包 ID（按首次写入顺序去重）。source 是玩法来源，sourceId 区分授招单件、出借者、衍生键或本体。baseMp 是基础消耗；实际战斗报价请用技能提示 cost。装备 affixes 是额外词条数量；合栈不虚构编号。地图说明先取有效事件，空白退回地点，耗时来自同一标记的互动预览，单位为时辰，1 时辰等于 2 小时。
- 每包 1–256 条，key 长度 1–80，不能含空白、控制字符或冒号。同页同键同包报错，跨包整行替换，记录警告与 `History("panel","character:strength")`。未知字段、错用列表、错误条件、译文和重复键在发布前拒绝。
- 打开即刷新，显示期间约 200 毫秒同步一次。按行键与对象身份定位，换人重置，换装或重排后保留仍存在的行，否则夹到相邻位置。读档时人物页与日志用新状态重建，旧详情关闭。关闭面板、切包、离树后旧订阅失效。选中位置不写入存档。

例如希望在物品详情里看总数、在人物页只列已解锁天赋，可以在同一数组里放这两行：

```json
[
  {"page":"item","key":"stock","text":"{name} × {quantity}","detail":"{description}"},
  {"page":"character","list":"talents","when":"unlocked","key":"talent","text":"{name}","detail":"{owner} · {description}"}
]
```

物品随库存条目，不靠名字查找；移除后再获得同种物品也不会接管旧说明。要启用[悬浮和点查](reading-inspection.md)，行所属包还须必选 ui.inspection 1.0 和 ui.rich-text 1.0。
