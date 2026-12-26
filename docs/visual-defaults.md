# 原版风格的默认组件

[启动器、主题管理与标题](launcher-and-title.md)已接入。存量页面逐页接入，原版标题保留现有排版、题字、按钮和流程。选样中的附加包、账目、信件与战斗为演示数据。

| 场景 | 选样与用途 | 正文字号 / 附加行距 | 题签与操作 |
|---|---|---|---|
| Launcher | D 墨色江湖，深色底、浅金焦点、加载顺序和分类分区 | 黑体 28 / 8 | 宋体，金底墨字 |
| Title | 保留现有标题 | 沿用 | 无新增组件 |
| Journal / Character / Item | B 的纸本、竖签与对页，配 A 的头像、墨刷和操作 | 文楷 34 / 10 | 朱题、墨刷按钮 |
| Dialogue | A 原头像、框线和深底，姓名与正文分行 | 文楷 38 / 12 | 金题，双行示例保留句间换行 |
| Term | C 素笺、朱印编号，允许层叠点查 | 文楷 28 / 8 | 文楷轻操作 24，悬浮着色，焦点描边 |
| Battle | A 原战场与单位，上下分布即时信息 | 黑体 28 / 6 | 毛笔短题、操作用墨刷，读数黑体 |
| Document | B 左目录、右正文 | 文楷 34 / 10 | 朱题，翻页轻操作 |

启动器品牌简中使用马善政，繁中整行使用霞鹜文楷，英文使用宋体。分类、启动键和卡片名用宋体，说明和编辑文字用黑体。山水、朱印底框与金笺分开存放，标题和操作是实际控件。

## 结算、终局和系统

战果用浅色纸面、墨色边框和原有图标。摘要、战利品、完整名称与数量、统计、挑战进度分开阅读。失败、结局保留各自原图和继续入口。系统页沿用竹林，设置分栏滚动，底部保留存档、读档、删除和返回等操作。键盘焦点使用明框，长文本优先换行或在栏内滚动。

- 存读档用纸面槽卡。按下后切换筛选或页面，松开不能操作另一槽。等待覆盖、删除确认期间，如档案长度或最后写入时间改变，须重新选择。该检查不是内容比对或跨进程锁。
- 确认框默认选取消；切主题、语言、替换请求或换档后旧确认失效。须继续处理的提示会让短通知暂时退让；通知合并且不占用点击。系统保留无悔限制。控制台仅在原设置允许时可见。
- 默认参数可按[页面和控件](theme-parameters.md)覆盖。[预览样例](ui-preview.md)使用独立状态。主题管理与恢复窗口使用自身样式；OS 原生窗口外框、剧情图像、终局插画不由通用颜色参数替换。

## 地图、探索与战斗

保留原版地点图、头像、地形、角色和操作墨画。主题控制信息层；点击哪一个地点、移动几格、能否用药、谁来行动和何时结算，仍由原场景与游戏规则决定。

| 页面键 | 可以调整的部分 | 使用时留意 |
|---|---|---|
| `hud`、`map`、`location` | 常驻操作、地图正文、地点提示 | 头像进人物摘要；大地图拖动和滚轮不会顺便进入地点。切换主题后重新按下地点。 |
| `chest`、`lightness`、`strength` | 存取书页、训练题签、计时与说明 | 提示条不拦截拖动或击打。训练场范围、目标寿命、分数和奖品不由皮肤定义。 |
| `deployment`、`battle-status`、`battle-item` | 布阵卡、只读人物页与图例、战斗物品书页 | 必选、禁用和物品能否选到目标以当前场次为准。 |
| `battle`、`action`、`battle-log` | 上栏、数值、下栏按钮、技能、战报 | 青色可移动，金色可选目标，朱色为当前影响范围。展开战报时棋盘让位，松开时须仍是原有效格。 |

只改战斗读数，不必另做战斗界面。以下是简单主题的完整例子，带过渡时用 1.1：

```json
{
  "id":"jade", "scope":"game", "version":"1.1", "kind":"simple",
  "styles":{
    "battle:unit-bar":{"normal":{"tint":"#259572","background":"#102525"}},
    "battle:feedback":{"normal":{"fontSize":33}},
    "battle-log.body":{"normal":{"fontSize":26}}
  },
  "feedback":{"global":{"normal":{"transitionMs":120}}}
}
```

单位旁列出有限状态，指向人物可读全表与生命、内力、怒气，详细资料用状态按钮。技能短名在操作带中竖排，长名查看技能说明。战报保留写入时文本，简繁切换刷新当前控件。减少动效保留反馈时长，跳过战斗演出需内容包另行允许。悬浮说明、飘字、动作过渡都不是第二次指令提交。

## 人物、日志、行囊与交易

默认书册只给当前页的原生控件提供样式。保留人物头像、属性图标、物品品质色带、商店背景和店主。局部主题优先；切换[整页布局](ui-pages.md)时，使用原来的数据源和操作。作者可以通过[信息面板](info-panels.md)按需公开队友关系、基础值和修正来源、持有人、装备授招、任务及日志。主题不授予读取其他数据的权限。

| 页面键 | 玩家操作与边界 |
|---|---|
| `party`、`roster`、`biography`、`equipment`、`talent`、`skills`、`hero` | 拖动排序和点击队友各用原操作。属性显示基础值及括号中的净变化；切人后关闭旧加点选择。人物详览由内容包声明。 |
| `journal`、`detail` | 日志左侧按原序索引，右侧全文独立滚动。待办、行程详览、挑战记录按可用内容显示。返回日志保留定位。长说明可滚动，来源页只读。 |
| `inventory`、`recipient`、`refinement` | 清单和图格共用分类与标签，上下键移动焦点。◇ 是当前背包的条目号，用于区分同名独立装备；普通物品显示数量。条目号不代替装备实例 ID。锁组、材料和失败费用由改造规则决定。 |
| `shop` | 详情按当前币种显示报价。银价低于物品基价时对照原价。有限额时显示剩余数量。回购只在支持它的本次访问内开放。确认期间切肤、改显示环境或换对象需重新选择；余额变过再恢复仍需重新报价。 |

简单主题可以单独覆盖 `inventory.heading`、`inventory.count`、`inventory.empty`、`inventory.grid`、`inventory:tab`、`party.empty`、`detail:button`。示例（放在简单主题的 styles 对象内）：

```json
{
  "inventory.heading": {"normal":{"fontSize":50,"textColor":"#12483B"}},
  "detail:button": {"normal":{"fontSize":33}}
}
```

## 开局和阅读页面

开局保留原头像、纸框、掷点和门派选择。页面键为 `name-entry`、`portrait`、`creation`、`sect`。界面重绘只刷新说明，选中的人物、头像、已有属性与门派序号仍属于当前请求。门派资料和简介可分别滚动。

| 主题目标 | 写作与交互 |
|---|---|
| `dialogue.speaker`、`dialogue.body`、`dialogue.skip` | 短题与正文分开；当前字幕沿用开始时的语言，界面提示随新语言刷新。换肤保留已读位置；固定词条打开时先保留它依赖的原页，关闭后再重分页。幕间与视频外层为 `intertitle`、`cutscene`，不改变播放或剧情分支。 |
| `choice`、`choice.regular`、`choice.bold` | 题干与选项分别换行。超长题干可在题干上滚轮，或 Ctrl + PageUp / PageDown。选项沿用原索引，显示行数随字号变化。费用、风险、时限仍由内容声明；主题不读取隐藏信息。重排时先松开再重新选择。 |
| `document.body`、`history:rich-text`、`reading` | 文卷目录来自已经显示的段落，点击可定位。宽度小于 950 设计单位收起目录；PageUp / PageDown 每次移动正文视窗的 85%，Home / End 到首尾。折叠、回看和偏好窗口不执行文卷出口。回看使用当时显示和已结算的信息。 |
| `inspector.card`、`inspector.heading`、`inspector.body`、`inspector.pin`、`inspector.close` | 卡片朱印标层级，标题悬停可看路径。默认 T 固定，Shift+T 连续点查，Tab 选词、Enter 进入，Esc 逐层返回。放不下时保留路径，只显示当前一层；上下键或翻页键滚正文。 |

剧情页已显示的「回看」可用 F5，「阅读偏好」可用 F6；限时菜单不开放回看。两键不占用选项序号和点查的 Tab 路径。文卷内可直接聚焦底栏按钮。

例如将下列 JSON 作为游戏范围的简单主题导入。只改对白、普通选项、文卷字色和固定卡片边框，其他样式沿用当前默认值。可用轻量预览的 `dialogue` 与 `inspector` 样例检查前者和多层卡片；文卷和动态选项需要对应内容。

```json
{
  "id":"jade","scope":"game","version":"1.0","kind":"simple",
  "styles":{
    "dialogue.body":{"normal":{"fontSize":42,"textColor":"#D4F2D5"}},
    "choice.regular":{"normal":{"fontSize":39}},
    "inspector.card":{"pinned":{"borderColor":"#96251E","borderWidth":4}},
    "document.body":{"normal":{"fontSize":36,"textColor":"#24544C"}}
  }
}
```

## 接入方式

- [默认值](../src/Game.Presentation/Reading/DefaultVisual.cs)按区域选择。尺寸是设计单位，非屏幕物理像素。使用 [JianghuTheme](../src/Game.Godot/UI/JianghuTheme.cs) 的 Create(area, prefs, locale) 为**局部子树**创建独立主题。传入该界面的实际语言；返回 null 则保留原主题。勿写全局默认，切语言、偏好或重装时按新快照重建。
- 普通 Label、RichTextLabel、Panel、PanelContainer、Button 和横纵排布直接继承；题签 Label 用 JianghuTheme.Heading，数值用 JianghuTheme.Number。常规内边距 24，横向操作间距 18，焦点线外扩 4。常态、悬浮、按下、禁用及键盘焦点分别处理。词条的透明常态不缩小热区。手绘框、地图和头像由各页提供，组件不接管交互、遮挡、翻页或过长文案。
- 默认值仅作页内底层。既有控件显式样式、作者局部主题、[字体路由](fonts.md)、[行内格式](reading-text.md)仍由页面原有装配流程处理。新样式本身不解析 MOD，不新增供简单主题直接访问的字库别名。接入时优先保留玩家易读、夜读、高对比和字号行距；正文取 Body，批注取 Hint，选项保留原有 Option 流程。不要用底层默认值覆盖这些选择。启动器和战斗读数独立。
- 深底对白不可遮住说话人；词条优先保留原句和每层独立的解锁、返回区；战斗详情不得拦住行动目标。缩放和换语言后重新度量，不把 1920×1080 样稿坐标固定为实际视口。

## 随包字体与分发

| 字库原件 | 版本 | 用法 | 字节 | 版权与许可 |
|---|---|---|---:|---|
| 霞鹜文楷 LXGW WenKai | 1.530 | 阅读、对白、繁中短题 | 25,928,940 | [声明](../src/Game.Godot/Resources/Fonts/Bundled/Kai/NOTICE.txt) · [许可](../src/Game.Godot/Resources/Fonts/Bundled/Kai/OFL.txt) |
| 马善政 Ma Shan Zheng | 2.003 | 简中毛笔题签及短操作 | 5,857,936 | [声明](../src/Game.Godot/Resources/Fonts/Bundled/Brush/NOTICE.txt) · [许可](../src/Game.Godot/Resources/Fonts/Bundled/Brush/OFL.txt) |
| Noto Serif CJK SC | 2.003 | 启动器宋体 | 24,543,080 | [声明](../src/Game.Godot/Resources/Fonts/Bundled/Serif/NOTICE.txt) · [许可](../src/Game.Godot/Resources/Fonts/Bundled/Serif/OFL.txt) |
| Noto Sans CJK SC | 2.004 | 数字、易读及补字 | 16,437,364 | [声明](../src/Game.Godot/Resources/Fonts/Bundled/NOTICE.txt) · [许可](../src/Game.Godot/Resources/Fonts/Bundled/OFL.txt) |

以上 Regular 原件采用 SIL OFL 1.1，可免费商用、嵌入并随游戏分发。保留各自版权和完整许可，不能单独出售字体。四份原件共 72,767,320 字节。当前不做子集、修改或重命名；若另改须遵守保留字体名等条款。发行时在用户可读位置附上各组 NOTICE.txt 与 OFL.txt，复核成品，不凭文件名判定许可。MOD 字体由提供方另备授权。

每个装饰字库缺字时按基线对齐后回退随包黑体，不依赖系统补字。繁中（zh-Hant 及其地区、zh-TW/HK/MO）短题和按钮整段改用文楷，避免大量毛笔字缺字。已有语料覆盖不代表扩展字、自由命名或各地区字形全部满足。

旧 assets/font 下两件本地原版字库缺少单独再分发依据，三个预设均排除，保留本地对照。在无旧字库的发行环境，旧控件用原有回退，字形可能不同；另核 Windows 成品、共享包和外置文件，勿直接复制开发树。
