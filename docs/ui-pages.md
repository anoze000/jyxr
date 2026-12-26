# 高级主题：声明式页面 1.0 / 1.1 / 1.2

标题见下方「标题专用 1.2」，其余章节的返回、字段与动作要求针对游戏内页面。以下为 1.0 兼容布局。需要动态标题、禁用提示、条件动作、商店或专用控件退路，见 [1.1 数据绑定与高级控件边界](ui-page-bindings.md)。

[可运行示例](../tools/ThemeCheck/Examples/ui-pages.json) · [主题参数](theme-parameters.md) · [高级主题资源](theme-resources.md) · [装配与排序](launcher-and-title.md)

## 五分钟换一个背包

在主游戏或普通扩展的 mod.json 的 capabilities 中加入必选项 `{"id":"ui.pages","minVersion":"1.0"}`。文件放在 **data/ui-pages.json**，不是简单主题导入文件。只重排也属于高级主题。可以只取示例数组中的第一项，不需要美术包。例如：

```json
[
  {
    "version":"1.0","theme":"ledger","page":"inventory","root":"book",
    "nodes":{
      "book":{"kind":"column","children":["items","brief","inspect","original","exit"]},
      "items":{"kind":"collection","columns":2,"pageSize":6},
      "brief":{"kind":"detail"},
      "inspect":{"kind":"button","action":"open"},
      "original":{"kind":"button","action":"native"},
      "exit":{"kind":"button","action":"back"}
    }
  }
]
```

启用该包，在 Godot 启动参数的双短横线后加 `-- --ui-pages=ledger`（已有分隔符只追加后半段）。这是开发预览入口，仅在[主游戏主题策略](theme-selection.md)允许时临时选用，不写偏好。未指定或预览不可用时按策略和玩家设置处理，某页没有定义时使用原生界面。宿主通过 UIRoot.ThemeSelection 选择与还原。不要用简单主题的 ThemeCheck check 命令校验此文件；正式装配负责解析、关联资源和报错。

将 columns 改成 1 即列表。物品选择跟随本会话的条目编号，换页后选中相同相对位置或最后一个有效项；换序或改列时定位同一件，移除时取最接近的有效位置。空包不产生槽，详情按钮不可用。查看详情沿用游戏本来的详情、选人和使用资格；原界面按钮可以回到原生分类、标签等操作。

## 组件树

每个文件是 UTF-8 数组，最多 2 MiB、1～128 项，同包同 theme/page 唯一。主题名和节点 ID 遵循[简单主题标识规则](theme-parameters.md)，区分大小写。按有效加载顺序，后一包整页替换同名主题的同一页；停用后重新装配恢复前一份。资源仍按槽位覆盖。装配会验证每份声明，拒绝未知字段、重复键、重复挂载、环、孤立和未定义节点，错误附文件、数组下标或节点名。翻译包不提供页面。

- root 引用 nodes 中的一个节点。每页 1～128 节点，根深度 0，最深 12。children 顺序决定排列和绘制顺序。只允许单亲树。
- inset 为四边安全距离（0～96，默认 20，不超过短边的八分之一）。collapseAt 是窄屏阈值（320～2400，默认 720）。以逻辑像素计。安全区内宽度不足或玩家正文/选项字号达到 44 时改成单列，长文本自动换行，滚动容器跟随焦点。Tab、Shift+Tab、方向键导航，确认激活，Esc、右键交由原页面返回流程。
- row、column 是横排、竖排容器。流式子节点 weight 是分配剩余空间的相对权重（1～20，默认 1）。行、列与 collection 支持 gap（0～64，默认 12）。collection 的 columns 为 1～12、pageSize 为 1～100，默认 1、12，宽度不足自动减列。
- text 用 field 读取本页提供的字符串，button 用 action 选择既有操作。动作不能写命令、脚本和表达式。普通控件沿用主题样式及阅读偏好。例如同时应用的简单参数可以用 `"inheritance":{"roster":"none"}` 让人物页独立。
- 每页至少各有一个流式 back（关闭）与 native（切回原生）按钮。每个 hotspot 的动作也必须另有流式按钮，确保裁切后可键盘访问。原界面只恢复本次打开的这张页面。

|page|文字字段|专用组件与动作|
|---|---|---|
|inventory|title、count、selected|必须恰有一个 collection、一个或多个 open 按钮；可用 detail 展示所选物品说明。|
|roster|name 必须出现；level、hp、mp、xp、attack、defence|portrait 用当前人物立绘；previous、next 循环切换队友。equipment、skills 转到原生对应页签。建议同时提供两种切人按钮。只重排队伍人物页，开局掷点和战斗查看保留原入口。|

## 手绘画布与热区

完整示例的 atlas 人物页需要[资源表及媒体索引](theme-resources.md)。用同一主题 ID atlas 定义必需 image 槽 paper（底图，1000×500）和 seal（透明印章，150×150），分别指向实际图片键。示例里的印章打开装备页，菱形区域打开武学页。底图应画出菱形提示，等价的文字按钮应清楚标示操作。没有这两个资源时只取示例中的背包声明。

1. canvas 的 size 为设计宽高，两边各 64～8192。fit 默认为 contain（完整等比显示），cover 则等比铺满并居中裁切。画布与输入共用一个变换。可在一页并列或上下布置多幅画布。
2. children 可放 image、portrait、text、hotspot、block。按从底向顶排序。rect 为 [x,y,宽,高]，宽高为正，转换后必须在设计画布内。anchor 可选 topLeft（默认）、topRight、bottomLeft、bottomRight、center。右下角向内缩 20 的 80×60 热区可写 `"anchor":"bottomRight","rect":[-20,-20,80,60]`。画布文字被裁切、过小、溢出或启用特殊阅读色板时转至图下阅读区。
3. image 用 slot 引用同主题的 F94 资源，可使用整图、九宫格、图标、平铺及动画；纯装饰默认不阻挡输入。hotspot 接受左键，block 只挡输入。默认使用整个 rect；polygon 可用 3～64 个局部整数顶点，包括凹多边形，禁止自交、重复点或连续共线。无需重复首点。
4. 为 hotspot 或 block 写 slot 时，同时显示并按该必需 image 的透明度取样。alpha 为最低可点透明度 1～255，默认 1。与 polygon 并用时取交集。裁切区外不响应，前景命中后不穿透。页面语言切换沿用媒体索引，松开时位置不再命中或画面变换已改变则不触发。
5. 缺图、裁切、重叠、键盘无鼠标、长译文和大字都要逐项核对。可以只用文字按钮。不要用图上的数值当权威数据，不要把文字画死在底图里。自定义条件、动作协议与专用控件另有接入边界，当前只支持本页列出的字段与动作。

## 标题专用 1.2

在提供页的包内必选 `{"id":"ui.pages","minVersion":"1.2"}`。在 data/ui-pages.json 可以同时保留 1.0 背包、1.1 商店等页面；不要把其他页面改成 1.2。最简标题如下，换成自己的主题 ID：

```json
[{
  "theme":"river","page":"title","version":"1.2","root":"body",
  "nodes":{
    "body":{"kind":"column","children":["entries","restore"]},
    "entries":{"kind":"menu"},
    "restore":{"kind":"button","action":"native"}
  }
}]
```

- 有且仅有一个 menu 和一个常驻 native 按钮，均须在流式布局中。menu 留出至少 440 × 300 逻辑像素；布局底边给切包或子页返回留位。允许 row、column、canvas 和来自主题资源槽的 image；画布内仅放图。
- 不在布局中定义游戏动作、热区、角色字段或 bind。显隐、禁用、提示、动态文案和动作请在 [titleNavigation](title-navigation.md) 描述，让原生布局与整页布局共用一套交互。菜单槽会滚动并跟随焦点。
- [完整分栏示例](../tools/ThemeCheck/Examples/title-river/data/ui-pages.json) · [资源槽](../tools/ThemeCheck/Examples/title-river/data/ui-themes.json) · [菜单优先级与恢复](launcher-and-title.md) · [预览命令](ui-preview.md)。
