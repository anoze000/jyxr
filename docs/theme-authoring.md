# JYXR 主题制作指南｜从一处改色到两张整页

[最小模板](../tools/ThemeKit/starter.json) · [参数成品](../tools/ThemeKit/reed-tide.json) · [汀月行舟源工程](../tools/ThemeKit/tingyue/) · [画面规范](theme-art.md) · [给 Gemini 等工具的任务书](theme-ai.md)

## 我该用哪一种？

|想做什么|带走什么|玩家怎么用|
|---|---|---|
|只想换字色、字号、边框、已有图标或条件样式|单个 UTF-8 JSON，无需资源和脚本|进入相应的主游戏，按 F7 → 导入简单主题 → 选中 → 选用主题。启动器样式另选 launcher 域。|
|换布局、引入自己的字库和图、绑定动态介绍或动作|完整展示扩展 ZIP，或并入自己的主游戏|从启动器按 MOD 安装、启用，再在主题管理中选高级主题。切换布局时按提示重启。|
|只想规定主游戏初始外观或可选集合|主游戏自己的 [选择声明](theme-selection.md)|作者可设自由、限定或强制。扩展不能强制玩家选用。|

玩家拿到成品只需支持这些能力的客户端和对应主游戏。**不需要 Godot 编辑器、SDK 或 Python。** 本页从仓库根目录（有 src 和 tools）用 PowerShell 操作。每次给工程、预览输出和压缩包选新位置；示例用相邻的 ThemeLab。参数校验用仓库规定的 .NET SDK，制包用 Python 3.12+ 标准库。出图另需 Windows、Godot 4.8 stable .NET 控制台、可用的 OpenGL 桌面和本地已转换的 jyx-original。自动定位不到 Godot 时给预览命令加 `--godot "路径到控制台.exe"`。源码和主题不提供主游戏。

## 路线一：把背包标题换成青色

1. 复制 **starter.json**。最外层 version 为 1.0、kind 为 simple、scope 为 game；取一个不会重名的 id，如 reed。这个模板只写了下面一条覆盖，其他地方延续原样。
2. 打开[控件目录](../src/Game.Content/Themes/theme-catalog.json)。找 targets 下的 inventory.heading，沿 profile 找状态，再查 parameters。第一条命令可生成独立 HTML，双击后用中文名、目标、状态或字段筛选，展开查值域。其余命令直接查询引擎。不要猜控件名或拿翻译当键。
3. 改 normal 下的 textColor，保存并校验。文件名可与 id 不同，管理器安装时使用内部 id。不要加注释、重名字段、尾逗号、图片路径或脚本。上限 256 KiB。

```json
{
  "version": "1.0",
  "kind": "simple",
  "scope": "game",
  "id": "reed",
  "styles": {
    "inventory.heading": { "normal": { "textColor": "#156058" } }
  }
}
```

```powershell
python -B -X utf8 tools/ThemeKit/catalog.py ../ThemeLab/catalog.html
dotnet run --project tools/ThemeCheck -- catalog
dotnet run --project tools/ThemeCheck -- show game inventory.heading
dotnet run --project tools/ThemeCheck -- check game tools/ThemeKit/starter.json
```

**扩展为 reed-tide**：另存新文件，换 id，版本升到 1.1。对照[完整文件](../tools/ThemeKit/reed-tide.json)依次增加下列项。conditions 与 styles 并列。多个主题不会叠加，交付的是一份完整主题，而非依次导入的补丁。

|新增位置|用途与可观察结果|
|---|---|
|styles → global → normal|支持边框的控件用 #AE8C50。纹理底框保留原画的边；要用纯色替换须显式给 background。|
|styles → inventory → normal|背包边框优先用 #2C6259，其他页面继续继承。|
|styles → inventory.heading → normal|标题青色，字号 52。删掉字号即恢复上层或控件原值。|
|styles → inventory:tab|分类选中和悬停各给一套前景、底色，移开后看选中态。|
|styles → battle:unit-bar 和 conditions → low-health → battle:unit-bar|普通生命条 #45B99A；示例中 29% 显示 #FF784E，30% 仍为青绿。阈值由战斗页发布，主题只改显示。|

每个状态下逐字段合并：全局 → 组件 → 页面 → 页内组件 → 单控件。同层条件可替换该层常态字段。可用状态、继承白名单、反馈、优先级及易读偏好见[参数协议](theme-parameters.md)。目录中 128 个目标含 56 个页面范围，页名可用来限定参数，不能据此推断它允许整页替换。

```powershell
dotnet run --project tools/ThemeCheck -- check game tools/ThemeKit/reed-tide.json
python -B -X utf8 tools/UiPreview/render.py --page inventory --sample full --theme tools/ThemeKit/reed-tide.json --out ../ThemeLab/bag
```

**自己试一次报错**：用副本把 52 改成 101，check 应退出 1，指出 `$.styles['inventory.heading'].normal.fontSize`（18～100 整数）。修回 52 再校验。把两份有效文件依次导入，在 F7 里先选 reed，再选 reed-tide；观察标题和分类，滚到最后一项。无效输入不改当前选择；同 ID 不覆盖，迭代时另取新 ID 或先用预览工具。点「恢复默认」清除个人指定，跟随主游戏；在自由策略下明确选「原版界面」则固定原生。

## 路线二：安装可编辑的《汀月行舟》

![汀月行舟人物页底图，姓名、立绘和两个徽章由页面另行装配](../tools/ThemeKit/tingyue/assets/art/riverfolio/river.png)

这是给 jyx-original 用的展示扩展。包 ID **riverfolio**，主题 ID **tingyue**。只替换背包和队伍人物页。图片、文字、条件、字体和页面均在包内；人物、物品和肖像来自正在玩的主游戏。没有已转换的原版时仍可编辑模板、校验参数、制包；下述出图和安装需要对应主游戏。

### 1. 生成工程

```powershell
python -B -X utf8 tools/ThemeKit/kit.py create ../ThemeLab/riverfolio
```

也可解压已有完整 ZIP 后进入 riverfolio 目录。仓库中的 tingyue 是**源模板**，生成工具才会从本仓库补齐字体、许可与署名，无需下载。改生成的副本。手头只有源模板时，直接拿它做预览会缺附件和字库。

|文件（相对工程根）|从哪里改起|
|---|---|
|[mod.json](../tools/ThemeKit/tingyue/mod.json)|type 为 addon、saveImpact 为 none、依赖主游戏。保留用到的 10 项能力与最低版本；不把显示扩展伪装成游戏。|
|[data/ui-pages.json](../tools/ThemeKit/tingyue/data/ui-pages.json)|页面树与动作。先改背包的 columns、pageSize、gap，再试移动人物徽章。|
|[条件](../tools/ThemeKit/tingyue/data/conditions.json)和[文字](../tools/ThemeKit/tingyue/data/reading-texts.json)|决定有没有选择，拼接数量、姓名、悬浮说明及繁中变体。|
|[主题槽](../tools/ThemeKit/tingyue/data/ui-themes.json)和[媒体索引](../tools/ThemeKit/tingyue/data/media-index.json)|把页面 slot 对应到 key，再到 assets/art。preview 同时是管理器图。|
|[字库](../tools/ThemeKit/tingyue/data/fonts.json)和[配色](../tools/ThemeKit/tingyue/data/ui-theme-selection.json)|声明一张书法字面，配色采用和布局同名的参数文档，不声明 policy。|
|[legal.json](../tools/ThemeKit/tingyue/legal.json)、LICENSE.txt、FONTS.txt|分别说明包、代码和图样、字体的来源和许可；替换素材时同步更新。|

### 2. 顺着一次操作读页面

- **背包**：从 root 的 folio 起，column 内放横幅、表头、主体、页脚。spread 是 row，collection 和 detail 分别占 3、2 份宽度。collection 每页 10 项、两列。将 columns 改为 1 时先把 pageSize 降到 5，观察空包、长名字、最后一页，以及键盘能否到达「返回」。不要把 80 项样本误作上限。
- **动态绑定**：条件 chosen 读 `input_bool('hasSelection')`。有选择，name 展示 selected × quantity；否则走 empty。inspect 的 enabled、reason 与 hint 共享这一事实。有物品时悬停 350 毫秒显示名称和结果说明；空包立即提示原因；删除 hint 可关闭这个提示。open 只进原生详情。没有替代交易或使用物品的权限。关掉详情后再操作其他页。
- **队伍人物**：album 内的 scene 是画布，画面上依次铺背景、肖像、姓名、等级、装备和武学徽章。切换队友时标题和数值一起更新。装备与武学动作转入当前人物的原生页签；底部有同动作的普通按钮，Tab 后按回车可操作。保留 native 和 back；「原界面」只退出这次整页，不清偏好。坐标改法见[美术规范](theme-art.md)。
- **数据边界**：输入和动作按页面开放，见[绑定表](ui-page-bindings.md)。只有背包 inventory、队伍人物 roster、商店购买 shop 及[作者标题](launcher-and-title.md)有对应的整页协议；标题用 1.2 和专门的菜单规则。没有任意脚本入口。需要专用控件时先给受支持的等价操作；不可用能力按[布局与退路](ui-pages.md)处理。其他页查参数目录。

### 3. 先出图，再生成 ZIP

```powershell
python -B -X utf8 tools/UiPreview/render.py --addon ../ThemeLab/riverfolio --batch tools/ThemeKit/shots.json --out ../ThemeLab/preview
python -B -X utf8 tools/ThemeKit/kit.py pack ../ThemeLab/riverfolio ../ThemeLab/riverfolio.zip
```

打开 preview/index.html：[十张图的计划](../tools/ThemeKit/shots.json)中 01～04 是简单主题，05～07 是空包与双语满包，08～10 看简繁人物和 960×540 小窗。批计划里的 theme 路径相对计划文件，layout 写主题 ID；同包同名参数自动配对，显式传 theme 则改用指定参数。不带扩展单独截原生图做对照。要迭代媒体和页面须重新运行；watch 只看计划和简单文件。

逐图看 JSON 的 layout、effective、controls 中各值的来源，再看 findings 和 review。有图也可能是原生回退。scroll-target、no-hit-sample 要滚到目标位置复核；no-tab 要检查等价按键（点查默认为 Shift+T）。命中采样不能证明点击后的业务结果。[预览命令](ui-preview.md)支持 17 类页面，其中 layout 只接受 inventory、roster、title/author。shop 需在相应游戏商店实际检查，勿编造预览参数。

pack 按声明的包 ID 写唯一顶层目录，用新 ZIP 名，输出件数和 SHA256。只做目录、文件与 JSON 检查，**不会代替装配和试用**。文件白名单和附件限制见[预览](ui-preview.md)；本模板成品 18 件，无脚本、PCK、原版图片、截图或存档。

### 4. 给玩家的安装卡

1. 在启动器导入 **riverfolio.zip**；也可把压缩包里的 riverfolio 目录完整放入 mods，确认只有一层 `mods/riverfolio/mod.json`，重新扫描。在对应主游戏的社区模组中启用「汀月行舟」。主题管理的「导入简单主题」只收参数 JSON。
2. 启动此组合，按 F7。两行都可能显示 tingyue (riverfolio)，看右侧的类型和完整键。选 **advanced:riverfolio:tingyue** 获得页面和配色；simple:riverfolio:tingyue 只有配色。仅启用扩展不等于选用布局。
3. 点「选用主题」。出现待生效时完整退出客户端，再用同一组合启动；只回标题不算重启。进背包检查有无横幅，进人物页切人、换语言、点两枚徽章。包未准备好可取消待生效。
4. 卸下前先选「原版界面」或「恢复默认」，按提示重启，再在启动器停用扩展并应用。主游戏如果强制某个外观，按作者要求恢复依赖。主题选择按主游戏保留，不写进角色存档。

## 给第二个主游戏适配

同一份作品能否兼用，取决于**引用了什么**，以及**主游戏允许选什么**。

- 单独的 game 参数 JSON 可以在多个游戏中共用，按内部 id 安装一次。启动器自己的样式库是另一套。主游戏之间共享可用的本地文件，各自保留当前、待重启和恢复默认的选择。把一款游戏恢复默认不会清掉另一款游戏的选择。
- 仅用公开页面、已声明的能力和包内资源时，展示扩展可以写 `"dependencies":[]`。通用包仍须声明 type、saveImpact、能力版本等必填项。原有示例依赖了 jyx-original，因此不会跨主游戏自动启用。引用特定主游戏的图片、标签或数据时要保留对应依赖；不要把两个互斥的主游戏都填进 dependencies 来表示“二选一”。
- 同一界面在第二个游戏上要用第二个游戏的数据显示。用当前语言下原生界面的姓名核对绑定，不能用数据文件中的初始名或 ID 代替。画布对长名要留白，另外检查键盘焦点、正文大字和可读性设置。没有对应入口的页面不会因安装主题自动出现。
- 用主游戏的 policy 控制能否选择。free 下暂时缺少个人选择可回退，偏好仍可保留；limited 下名单可以只留 original；高级默认省略 mode 即强制，仅接受指定项，缺失时需要修复装配。操作前先区分当前生效、待生效与不可选。切换游戏或重进标题不等于重启客户端。

### 只加一个配色图层

假定基础扩展 `dippermap` 的版本为 `1.0`，已声明需要的资源和页面，底图为 `assets/art/dippermap/atlas.png`。新建独立扩展，放入同路径同尺寸的新底图，其他文件不用复制。仅替换文件可不另注册主题或资源槽。示例清单：

```json
{
  "id":"dipperfrost", "type":"addon", "name":"星图 · 霜青",
  "version":"1.0", "saveImpact":"none",
  "dependencies":["dippermap"], "dependencyVersions":{"dippermap":"1.0"}
}
```

两层都依赖基础包时，让基础包排在前面，再调换两层的相对顺序。后载入的同路径文件胜出，其他徽章仍来自基础包；停用上层、应用组合后应看见前一层。图层在 MOD 列表中管理，仍选基础布局的完整键 `advanced:dippermap:dipper`。它不会因为替换了一张图而多出一套可选布局。

**兼容性排查**：

1. `dependencyVersions` 精确匹配包版本，字符串 1 和 1.0 不同。minClientVersion 是客户端最低版本，capabilities 的 minVersion 是能力最低版本。失败时先看哪项不满足；不应删掉检查让它勉强进入游戏。
2. Windows 启动器的 ZIP 导入按 MOD 的 id 替换整个旧目录。自己的修改请保存在外部工程；不要把旧版独有文件留作新版的隐含依赖。主题管理器导入本地简单 JSON 则不会覆盖同名文件。
3. 先确认第二个主游戏的原生页面能打开。人物页会同时构建各原生页签，成长表使用默认键 default；只提供其他键的游戏需要给相应角色显式指定已有的 growTemplate，例如 `"growTemplate":"sample_growth"`。单独通过清单校验不代表人物页依赖齐全。
4. 预览指定 hover 时，看控件报告里的实际 state。禁用的按钮即使指针悬停仍可能是 Disabled；用可操作的按钮另验 Hover。命令预览只针对本地 jyx-original；验证第二款主游戏应在隔离安装中实际选用，记录运行中的主游戏、顺序、显示语言、主题完整键和恢复后的画面。

## 换成自己的作品

复制到新目录，改 mod.json 的 id、name、version、dependencies。将 riverfolio: 引用前缀、riverfolio/ 图片键及同名资源目录成组改名。同步改两个页面的 theme、ui-themes 的 id、配色主题 id、预览计划的 layout；修改 river.brush 时改字体声明和所有文字分支。**不同设计请使用独立 ID**：同名页面按加载顺序整页覆盖，资源按槽覆盖，不能靠改文件名避开冲突。主游戏内置时合并声明和表、调整引用，不依赖自己的包。见[加载顺序](launcher-and-title.md)、[装配](theme-resources.md)和[选择策略](theme-selection.md)。

交付时写明主游戏与依赖版本、主题完整键、适用页面、语言、授权、操作与撤销。先查能力版本、文件路径和报错节点；缺图看 slot → key → 语言变体 → assets；字体缺字查真实字面与回退；同名参数出错时两行都可能不可用。没有声明的功能请列出限制，保留原生路径。先验证空状态、长文字、键鼠、紧凑尺寸和恢复，再把成品交给玩家。
