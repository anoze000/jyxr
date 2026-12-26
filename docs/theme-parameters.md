# 简单主题 1.0 / 1.1 · 编写、查询和校验

[机器目录](../src/Game.Content/Themes/theme-catalog.json) · [示例](../tools/ThemeCheck/Examples/) · [启动与旧标题配置](launcher-and-title.md) · [校验工具](../tools/ThemeCheck/Program.cs)

当前可在游戏外编写、查询和校验主题，在引擎中独立导入为只读参数快照。[高级主题资源](theme-resources.md)通过主游戏或扩展装配；当前组合明确公开的无字图片与提示音可在 game 入口用 `theme:主题ID:槽名` 引用，导入时须传入本次装配的 MediaIndex。已接入[共用控件](#宿主接入与查询)，可在主题管理器中导入和选用。参见[从模板制作与发布](theme-authoring.md)。示例不自动安装，不会改写原版。

## 从一个按钮开始

把下面内容保存为 UTF-8 的 `ink.start.json`。它只把标题「启程」的常态字号指定为 56，追忆、抚琴、文字内容及点击动作均沿用原设置。随包提供、选择默认、实际生效与恢复见[主题策略](theme-selection.md)。

```json
{
  "version": "1.0",
  "kind": "simple",
  "id": "ink.start",
  "scope": "game",
  "styles": {
    "title.start": { "normal": { "fontSize": 56 } }
  }
}
```

在仓库根目录（含 `src` 和 `tools`，需项目 .NET SDK）运行：

```powershell
dotnet run --project tools/ThemeCheck -- show game title.start
dotnet run --project tools/ThemeCheck -- check game ink.start.json
dotnet run --project tools/ThemeCheck -- check launcher tools/ThemeCheck/Examples/launcher.json
dotnet run --project tools/ThemeCheck -- catalog
```

`show` 查看单个目标的状态、字段、参考值与可用资源；`check` 独立读取一份文件，成功输出协议、范围、ID 和参数总数；`catalog` 输出引擎实际内嵌的完整 JSON。退出码 0 成功，1 文件、内容或目标错误，2 参数用法错误。可直接打开上方机器目录，无需编译即可查表。

## 如何找到要改的地方

| 选择范围 | 示例 | 含义 |
|---|---|---|
| 全局 | `global` | 当前入口内的通用样式 |
| 组件 | `component.button` | 标准按钮，与墨迹贴图按钮分开 |
| 页面 | `document` | 长文窗口 |
| 页内同类组件 | `choice:ink-button` | 剧情页的墨迹选项按钮 |
| 单个语义控件 | `inventory.grid`、`inspector.card` | 背包网格、每层词条卡；复用控件按用途引用 |

只使用 `targets` 中完整列出的键，不能自行拼出新目标。不要用汉字标题、翻译键、场景路径、控件序号或物品实例 ID。现有目标不会因显示语言、节点换序而改名。页面编号和研究批次也不能用作键。

1. 在 `targets` 找 ID 和 `scope`。主题文件只可指定 `game` 或 `launcher`，每个文件一个范围。目录中的 `shared` 表示两个入口各自可用；它不会让一个主题跨两个入口生效。
2. 用目标的 `profile` 查 `profiles`。状态可有常态 normal、悬停 hover、按下 pressed、禁用 disabled、焦点 focus、选中 selected、固定 pinned；目标只接受列出的状态及其字段。例如 `inspector.card` 的固定态可以改边框，不能改内距。只写某一状态即可，不要求补齐常态。
3. 在 `parameters` 查类型、单位和上下限。整数按设计像素填写，含两端，不写单位、引号、小数或公式。颜色用 `#RRGGBB` 或 `#RRGGBBAA`，透明度在最后。格高不含间隙，网格 spacing 表示纵向间隔。参数合法不保证所有分辨率都排得下。
4. 默认 `fallback: inherit`。缺少的字段由上层或原界面提供，原本有阅读偏好、旧标题配置或动态适配时保留原来源。`baseline` 表示现有常态的静态参考值，例如标题字号 60、背包格高 180；没有静态值时不猜测。它不是自动填入的值。删除某个覆盖即可让它继续沿用原设置，不能用 null 代替。
5. 资源只填与范围和类型一致的公开别名。例如目录中的普通墨迹 `builtin.ink`、醒目墨迹 `builtin.ink-bold`，正文字体 `builtin.ui`、标题字形 `builtin.martial`。当前游戏有效组合显式公开的[字体](fonts.md)可用 `font:字体ID`，需传入本次 MediaIndex。目录的 source 是宿主定位信息，不能用作主题值。字体别名不保证设备覆盖所有字形。

试改[跨页与词条固定态](../tools/ThemeCheck/Examples/reading.json)、[内置图和字体](../tools/ThemeCheck/Examples/builtins.json)、[启动器](../tools/ThemeCheck/Examples/launcher.json)。修改目标数量不限于一个；按内容划分类型，不按参数数量划分。

## 格式和失败处理

- 只读一个 UTF-8 JSON 对象，允许 UTF-8 BOM，文件最大 256 KiB，解析深度最多 8。大小写敏感，无注释、尾逗号、额外字段、空对象或重复键（含转义后重名）。五个顶层字段都必填。ID 长度 1～80，ASCII 字母、数字、短横线、下划线，可用点分隔非空段。基础版本字符串为 `"1.0"`；扩展文档为 `"1.1"`。
- 样式形状为 `styles → 目标 → 状态 → 参数 → 值`。例如 `$.styles['title.start'].normal.fontSize` 提示越界时，查字号范围 18～100。JSON 语法错误按行和字节定位。
- [SimpleThemeImporter](../src/Game.Content/Themes/SimpleThemeImporter.cs) 按环境创建；`ImportFile` 或 `Import` 完整校验后才替换 Current，失败保留上一份，旧快照不会跟着变。有效文件之间不隐式叠加。Reset 回到无覆盖。TryGet 只查精确覆盖，返回 false 表示本文件未设置；不会按查询顺序写回默认值。导入器不写玩家偏好、存档或 MOD 目录。
- F50 能力 `ui.theme-parameters` 1.0 表示可以解析本协议，允许纯展示扩展声明。独立文件不需要 mod.json。主题不得自带权限声明，主题能力不修改旧 titleStyle、titleMenu、titleNavigation。
- 新文件资源、整页布局、控件树及页面替换走主游戏或 MOD 的高级装配流程。把 kind 改为 advanced 仍不能从本入口加载。动作、条件脚本和代码不属于简单主题，任何主题身份都不提供任意代码执行权。

## 分层、状态和局部撤销

从[可直接校验的整份示例](../tools/ThemeCheck/Examples/cascade.json)开始，运行 `dotnet run --project tools/ThemeCheck -- check game tools/ThemeCheck/Examples/cascade.json`。启动器和游戏各有一份快照。纯五字段文档仍写 1.0；加下面任一节改写 1.1，仍须有非空 styles。三个扩展节均可省略。使用扩展能力的宿主包可要求 `ui.theme-parameters` 1.1。简单文件不带脚本、路径、动作或取值表达式。

- `inheritance`：以页面为键。省略或 `"all"` 继承全局和组件；`"none"` 隔离这两层；数组只放行列出的字段（含 sound、transitionMs）。不限制页面自身、页内组件和单控件。例如背包只写 `inventory.grid.normal.rowHeight`，其余格距仍继承；战场只继承 font、textColor；画廊不继承，但仍可写 gallery:button。
- `conditions`：公开状态 → 与 styles 相同的结构。页面只发布真假，未提供、读取失败、失效或撤销即不命中。战斗单位的生命条公开 low-health：存活、生命和上限为正且低于 30%，到 30% 即撤销；不改战斗判定或数值。其他页面可从[具名条件](reading-conditions.md)发布 low-health、unavailable、attention。主题不能自己指定变量、阈值或条件来源，也不能禁用按钮。
- `feedback`：目标 → 状态 → transitionMs / sound。transitionMs 为 0～1000 整数毫秒，控制标准按钮底色过渡。缺省、禁用、高对比或减少动效时直接落定。例：`"feedback":{"component.button":{"pressed":{"sound":"theme:ink:bell"}}}`。非正常态才可指定本次游戏装配公开的提示音。首次绘制、重新应用、撤销和单纯刷新均无声；只播放新进入状态中优先级最高的一条，遵守音效开关和暂停。

**逐字段合并**：先 normal，再 selected → pinned → hover → pressed → focus → disabled；禁用清掉悬停、按下和焦点，保留选中或固定。每个状态内按全局 → 组件 → 页面 → 页内组件 → 控件，同层先普通再条件（low-health → unavailable → attention）。只接受各目标公开的状态和字段；高优先级没有写的字段继续保留。焦点额外画双线，禁用额外画禁止标记。玩家易读、字号、行距、阅读色板与减少动效优先，标题保留作者字体。删除局部项后重新导入整份文件即可恢复上层；无覆盖恢复具体控件原值。独立页依然遵守可访问性设置。

## 宿主接入与查询

[运行时](../src/Game.Godot/UI/ThemeRuntime.cs) 在页面就绪后 Mount，Identify 绑定语义键，Mark 标明选中或固定，Observe 接收页面当次的 F62 快照，数据变化后由页面重新提供。Apply 接收已校验的 SimpleTheme，并按当前资源和入口再校验；Reset 恢复原界面。Trace 返回控件当前命中的参数、来源文件、目标、状态、条件和实际过渡时长。没有该字段表示使用控件自身设置；阅读偏好与可访问性属于绘制阶段，最终数值还需看实际控件。节点离树解除绑定，跨页重挂如需特殊角色应重新登记。

- 已接入启动器与库页、标题和作者导航、剧情与阅读、人物和交易、地图和战斗、结算、系统与存读档；已挂载树下动态加入的标准控件下一帧接入。普通按钮、下拉、标签、富文本、输入文字、面板、列表、滚动条、数值条与网格按类型识别。墨迹按钮、装饰图等按角色登记，避免改写头像、插图等内容。BoxContainer 用 spacing，ItemList 另支持背景与内距；纹理面板的贴图优先于纯色底框。已有贴图底框的按钮只改边框或内距时保留原图；填入 background 时才用纯色替换。
- 目录里的页面名是样式范围。import 作用于内嵌文件框的控件，load-error 作用于库页错误文字，language 随窗口使用启动器或游戏主题。gallery 只改画廊，music 只改临时曲目行，共用的选择框和普通选项仍属 choice。控件目标只命中实际登记的节点。[选择与切换](theme-selection.md)和主题管理器已接入。原版不自动选择示例。title.start、title.load、title.music 对应原生或旧式固定按钮，title.mods 对应角落入口；动态菜单用 navigation:ink-button。结构请见[标题整页与原菜单](launcher-and-title.md)。
- 结算与系统：settlement.detail 是摘要，settlement.rewards 是奖励栏标题，settlement.confirm 是继续按钮。通用弹窗用 confirm.body、confirm.accept 和 confirm.cancel。settings 控制内嵌选项，system 控制外围菜单；saves、ending、defeat、hint、toast、console 各自独立。诊断入口受原开关限制。样式不会改变是否能读档、支付、继续或重开。整页布局支持范围另见[页面协议](ui-pages.md)。
- 启动器底图和印记默认使用 builtin.river、builtin.stamp。原有 builtin.library、builtin.seal 仍可显式引用。四者均仅供 launcher 使用。主题管理器使用独立样式，防止故障主题挡住恢复入口。
