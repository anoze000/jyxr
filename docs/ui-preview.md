# 界面预览｜用正式控件出图

给主题和页面作者用的开发命令，不需要开档、装进游玩版、启动游戏剧情或在正式标题加按钮。运行目录是源码仓库根（有 `src`、`tools`、`mods`）。Windows、Python 3.12+、仓库指定 .NET SDK、Godot 4.8 stable .NET 控制台和已转换的 jyx-original。需要可用的桌面 OpenGL；编辑器导入可以无窗口，截图不能用空渲染器。预览工具从 PATH 查找 `Godot_v4.8-stable_mono_win64_console.exe`，也可加 `--godot <控制台 exe 路径>`。

若本地原版清单有[独立授权声明](launcher-licenses.md)，预览副本同时带入 mods/jyx-original.legal.json。它只影响启动器的内容提示。

## 直接出图

在 PowerShell 运行下列任一命令。输出必须是**新目录**，不要指向源码、MOD 或游玩版。第二次运行请换目录名。

```powershell
python -B -X utf8 tools/UiPreview/render.py --page title --out ../08_样图-标题
python -B -X utf8 tools/UiPreview/render.py --page dialogue --sample long --locale zh-Hant --size 1600x900 --theme tools/ThemeCheck/Examples/cascade.json --control SkipButton --state disabled --out ../08_样图-禁用
python -B -X utf8 tools/UiPreview/render.py --batch tools/UiPreview/examples.json --out ../08_样图-整组
```

打开结果的 **index.html**，点图看原尺寸，点“测量与来源”看同编号 JSON。[整组模板](../tools/UiPreview/examples.json)可删减、排序、重复同一页。每组 1～64 项，只编译和导入一遍。单页参数是相对于当前目录的路径；批量以计划所在目录为准。不要同时给批计划和单页参数，批模式只取 JSON 内各项。文件用 UTF-8，字段区分大小写，不允许重名和额外字段。

```json
[
  {"page":"inventory","sample":"empty"},
  {"page":"inventory","sample":"full","theme":"my-theme.json"},
  {"page":"inventory","sample":"full","theme":"my-theme.json","locale":"zh-Hant","width":1280,"height":720}
]
```

## 页面与状态

| page | sample（首项为默认） | 画面 |
|---|---|---|
| title | original、author | 默认原版基线；显式 author 可传游戏简单主题和标题整页 |
| launcher | library | 启动器，示例按钮 ThemeButton |
| themes | launcher | 启动器的主题管理子窗，示例按钮 Close |
| inventory | empty、full | 空背包、按 ID 固定的 80 项滚动压力样本，非容量上限 |
| roster | leader | 初始队首 |
| dialogue | long | 长对白当前页，示例按钮 SkipButton |
| inspector | three | 通过键盘展开渡口、白鹿桥和松风客栈 |
| battle | mixed、healthy | 正式战场组件，四人、低血量与状态对照，无战斗结算 |
| settings | display | 独立的设置项，支持简单主题 |
| system | menu | 竹林系统菜单和双栏设置 |
| saves | load、save、delete | 临时库空槽；不接受本地档案或路径 |
| settlement | loot、empty、loss | 28 项图标、空奖励和战败；只造展示数据 |
| ending | credits | 通关页 |
| defeat | retry | 失败页，不执行重开 |
| confirm | warning、danger | 两种确认样式，使用手动槽 1 的名称 |
| hint | long | 多行提示与滚动 |
| toast | tones | 普通、重要、错误通知 |

预览只渲染上述状态。切换战果与进度、已领取记录、坏档恢复、旧请求失效等须用实际会话另验。下拉菜单的原生窗口、自定义扩展代码和控制台命令均不能借样例执行。

- 默认简中 `zh-Hans`，繁中 `zh-Hant`；启动器与它的子窗也可用已有 `en`。默认 1920×1080，宽 640～4096、高 480～2400；窗口或显卡不能产生指定尺寸时拒绝以其他尺寸冒充。
- 先截默认图，在 JSON 的 controls 中找按钮名或相对 path，再用 `control` 加 `state`：hover（悬浮）、focus（聚焦）、disabled（禁用）。normal 表示自然状态，不填 control。只用可见的唯一按钮，优先稳定名称，带 @ 的自动名会因批次顺序改变。悬浮和焦点实际不可达时停止，查 render.log；不模拟购买或提交。
- `theme` 是简单主题文件。启动器使用 launcher 域，其他页使用 game 域；[样例](../tools/ThemeCheck/Examples/cascade.json)。参数仅在正式控件已开放的目标上生效。主题管理子窗只测它本身，没命中样式时会提示。title / original 仅供基线；试标题主题请用 title / author。原版对照请单独运行，不带扩展。未给参数时，选中布局会同时使用该提供包的同名配色（若有），没有配色则沿用页面本身的样式。显式 theme 优先，不与同名配色叠加。见[可预览的完整扩展](theme-authoring.md)。
- 针对已接入的声明式页面，传 `--addon <含 mod.json 的目录>`（可重复）并在请求中填 `layout` 的主题 ID。仅允许 jyx-original 下的纯展示 addon，saveImpact 为 none，除 mod.json 外只接受 data 内 JSON、assets 内 PNG/WebP/JPEG/TTF/OTF，以及包根可选的 [legal.json](launcher-licenses.md)（最多 32 KiB）及其 licenseFile、creditsFile 指定的同级 UTF-8 纯文本 .txt（每份最多 512 KiB）；不装入其他主游戏、PCK、程序集、脚本和存档。只用自己准备的本地可信资料。扩展装配失败要先修复输入；已装配但缺目标布局时回原生页并标明原因。

第一条用仓库内的标题示例；后两条先按[作者指南](theme-authoring.md)生成 ../ThemeLab/riverfolio 工程：

```powershell
python -B -X utf8 tools/UiPreview/render.py --addon tools/ThemeCheck/Examples/title-river --page title --sample author --layout river --locale zh-Hant --out ../08_样图-江月
python -B -X utf8 tools/UiPreview/render.py --addon ../ThemeLab/riverfolio --page inventory --layout tingyue --sample full --control inspect --state focus --out ../08_样图-账册
python -B -X utf8 tools/UiPreview/render.py --addon ../ThemeLab/riverfolio --page roster --layout tingyue --locale zh-Hant --out ../08_样图-手绘
```

## 重载与检查

加 `--watch` 后，每次改计划或简单主题内容，生成新的 v001、v002… 目录；停下按 Ctrl+C。沿用编译结果，逐版启动隔离渲染进程。改扩展资源、字体、驱动或源码须退出重开。单次批内复用同一装载路径；损坏主题优先回到监视中同路径同域的有效版本，否则用本批同域上一份有效主题，再没有就回原生。旧图和失败原因都保留。计划无效或文件暂不可读时看控制台，修正再保存。

- `plan.json` 为请求，`sources.json` 为宿主、原版清单文件、扩展及主题输入摘要。各图报告分开记 request、effective、source、documentHash、layout 和 scene；核对实际 style 的选择器、状态和条件，不能只看 ID。主题副本和日志可能含本地路径，转交前自行选取。
- `controls` 的 bounds / visible 是截图像素矩形和父级裁剪结果；字号与排版宽高是布局单位。hitSamples 取局部九点里第一个可用点进行鼠标移动，坐标属于所在视口，含嵌入窗口转换；不发鼠标点击。tabNext 是引擎实际给出的后继，禁用控件也可能处在途中。
- **机器定位**：主题或布局退回、声明槽缺图、常规文字缺字、可测溢出、屏幕裁切、鼠标被截、同级实色完全覆盖、显式焦点环断开、热区与框错位。诊断出现也会生成图；自动化请读 findings。**人工复查**：滚动、分页、省略号、富文本备用字体、占位图、无 Tab 或分组不明。**可接受**：忽略鼠标的底层或低透明装饰。还要看原图核对透明图案、遮罩、阅读对比度和构图；单点通过不能证明所有点可点。

## 接入另一页

1. 在 [请求表](../tools/ThemeCheck/PreviewModel.cs) 增加页面、固定样本和组合限制；不开放任意场景路径。
2. 在 [页面适配](../tools/UiPreview/PreviewPages.cs) 写 Seed、Present、Evidence、Dismiss，调用正式面板、排版和主题装配，使用确定性数据，离页释放并撤销样本。涉及新域时核对 [驱动](../tools/UiPreview/PreviewScene.cs) 的应用顺序和测量目标。
3. 增加整组样例、正常与故障对照和同条件正式图。按 [测量器](../tools/UiPreview/PreviewAudit.cs) 记录实际尺寸、来源、命中和边界。保持离页前后复测、渲染前后内存模型与档案摘要、余额、抽样和停表检查。
4. 入口只把驱动复制到独立临时工程；结束逐文件清理。冷导入在缓存生成前可能记录项目字体、主题资源加载信息；另查 build.log、import.log 和实际 render.log。运行时出现 ERROR 或未正常收尾即拒绝该次结果。无需把工具注册进正式游戏，也不提供拖放和属性编辑。
