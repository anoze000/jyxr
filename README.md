# jyxr

基于 Godot 4.8 stable .NET 和 .NET 11 的 2D 半即时制战棋 RPG 引擎与启动器。Windows 启动器可独立构建、空库启动，不需要安装 Unity 客户端。要开始游戏，请另行安装一个主游戏包，再选择需要的扩展。

**修改版 · 2026-12-26**　anoze000 在 [上游 JYXR](https://github.com/jyx-remake/jyxr) 的 `dcec8ee` 上迁入运行时与战斗重构、独立启动器、模组接口、多语言与界面主题，改用内容包配置和独立测试样本。参见[外部内容审查](docs/external-content-audit.md)、[阶段三代码审计](docs/audit-runtime.md)和[上游 55 项处置索引](TODO.md)。

## 开源协议与资源范围

项目本体采用 [GNU GPLv3](LICENSE) 开源，可按协议使用、修改和分发。分发时请遵守 GPL 要求，保留作者 **虹乡俗人** 及其他贡献者的署名、版权和许可声明。

引擎许可允许商用。启动器页脚提供[离线声明、随包许可格式与图片来源](docs/launcher-licenses.md)。随附的四款字体各自采用 SIL OFL 1.1，请保留其版权与许可文件。

外部主游戏、扩展、纹理、音频、字体和其他数据需另外确认使用与分发权限。第三方组件及子模块遵循各自许可。

## 开发与运行

准备 [global.json](global.json) 指定的 .NET 11 SDK（11.0.101，允许同一功能带的更新补丁）和 [Godot 4.8 stable .NET](https://github.com/godotengine/godot-builds/releases/tag/4.8-stable)（`Godot.NET.Sdk/4.8.0`）。在仓库根执行 `dotnet --version` 核对 SDK。只需启动器时直接按[独立构建说明](docs/exporting.md#独立构建-windows-runtime)操作。开发具体游戏时，由主包提供游戏数据和场景所需资源，见[配置与资源边界](docs/external-content-audit.md#内容包迁移)。

在新目录导入 [src/Game.Godot/project.godot](src/Game.Godot/project.godot)，不要复制旧版的 `.godot` 缓存。工程通过 `dotnet/project/solution_directory` 使用仓库根的 [engine-free-rpg.slnx](engine-free-rpg.slnx)。在启动器中选择主包与扩展。窗口模式由游戏设置管理，工程已关闭 4.8 内建的 Alt+Enter 全屏快捷键。

在简体中文 Windows 环境中，4.8 .NET 无窗口编辑器可能在扫描资源前崩溃。手动导入时使用 `--headless --language en --import`，这只指定编辑器语言。多版本 .NET 环境和模板配置见[导出与发布](docs/exporting.md)。

普通 .NET 测试使用仓库自带样例，无需原版游戏、玩家存档或参考子模块：

```powershell
dotnet test engine-free-rpg.slnx
```

Godot 节点、输入、动画和异步演出需在引擎内另行验证。文档中的原版兼容记录和[批量界面预览](docs/ui-preview.md)使用自行准备的内容包，不随源码提供原版数据、共享资源包或存档。

## 导出

仅构建 Windows 启动器可使用 [BuildRuntime.py](tools/BuildRuntime.py)。它在新目录编译、导入并导出单文件 `runtime/JYXR.exe`，无需游戏包、旧素材或旧版导入缓存。第一次启动空库时会提示安装主游戏。参见[独立构建和后装内容](docs/exporting.md#独立构建-windows-runtime)。

本体、共享资源包和签名配置见 [导出与发布](docs/exporting.md)。主要支持 Windows 和 Android，项目已提供对应导出配置；其他平台也支持，但尚未配置导出流程。

## 目录

| 位置 | 用途 |
| --- | --- |
| `engine-free-rpg.slnx`、`Directory.Build.props` | .NET 解决方案与共享编译设置 |
| `src/Game.Expressions` | 通用表达式解析与调用绑定 |
| `src/Game.StoryDsl` | `.story` 源码编译，复用通用表达式并生成类型化剧情模型 |
| `src/Game.Core` | 领域定义、运行态、战斗规则、剧情解释器和存档记录 |
| `src/Game.Content` | JSON 与剧情源码装配、引用解析与仓储校验；`SampleData` 为测试样例 |
| `src/Game.Application` | 会话、业务用例、MOD 模型、存读档与会话事件 |
| `src/Game.Presentation` | 不依赖 Godot 的展示流程与交互状态 |
| `src/Game.Godot` | 独立 Godot 工程，包含宿主 csproj、代码、场景、资源与导出配置 |
| `tests` | 普通 .NET 测试 |
| `mods` | 自行准备的 game/addon MOD，入口为 `mods/<modId>/mod.json` |
| `launcher`、`userdata` | 启动器设置与按主 MOD 隔离的玩家数据 |
| `src/Game.Godot/{assets,scenes,autoload}` | Godot 资源与场景；运行时节点由 bootstrap 创建 |
| `jyx-legacy-data`、`jyx-legacy-dll` | 原版与迁移参考，不是当前主运行路径 |

## MOD 与玩家数据

内容从各 MOD 的 loose `data` 与 `patches` 装配。内容字段引用的静态图片和音频分别放在 MOD 的 `assets/art`、`assets/audio`，其他 Godot 资源通过 PCK 扩展。加载顺序、资源优先级、补丁协议和存档影响声明见 [MOD 数据补丁](docs/mod-data-patching.md)。

剧情直接编写为 `data/stories/**/*.story`，加载 MOD 时由游戏在内存中自动编译。源码语法和示例见 [剧情源码编写指南](docs/story-authoring.md)。

旧剧情 XML 可使用 .NET 命令行工具转换，运行 `dotnet run --project tools/StoryXmlConverter -- "path/to/main.xml"`。输出规则与迁移复核见[原版 MOD 迁移](docs/legacy-mod-migration-guide.md#5-将剧情-xml-转成-story)。

项目数据根在编辑器下为仓库根（Godot 工程根的 `../..`），PC 导出后为可执行文件目录，Android 为 `/storage/emulated/0/JYXR`。启动器配置位于 `launcher/settings.json`；存档、全局档案和设置位于 `userdata/<主MOD id>/`。`mods` 与玩家数据独立于 Godot 的 `res://`，迁移宿主目录不会移动玩家存档。

`autoload` 中的运行时节点并非项目设置中的 autoload。启动与存储边界见 [运行时架构](docs/runtime-architecture.md)。

## 文档

| 主题 | 文档 |
| --- | --- |
| 代理协作约定 | [AGENTS.md](AGENTS.md) |
| 为游戏制作界面 | [主题入门与发布](docs/theme-authoring.md)、[素材规范](docs/theme-art.md)、[作者模板](tools/ThemeKit/)、[AI 任务书](docs/theme-ai.md)、[批量预览](docs/ui-preview.md) |
| 分层、会话、持久化、地图与全局事件 | [运行时架构](docs/runtime-architecture.md) |
| 剧情、地图 action、条件与控制台 | [游戏内容 DSL v3](docs/game-dsl-v3.md) |
| `.story` 源码语法、编译与诊断 | [剧情源码编写指南](docs/story-authoring.md) |
| MOD 内容扩展、编辑与迁移 | [内容扩展与数据补丁](docs/mod-data-patching.md)、[原版 MOD 迁移](docs/legacy-mod-migration-guide.md) |
| 战斗实现与状态效果 | [战斗运行时架构](docs/battle-runtime-architecture.md)、[Buff 指南](docs/buff-effects-guide.md) |
| 战斗扩展设计 | [Effect 与 Phase Hook](docs/battle-effect-phase-hook-design.md)、[伤害 Timing 设计](docs/battle-damage-timing-design.md) |
| 角色技能切换 | [技能切换](docs/character-skill-switching.md) |
| 待办与设计草案 | [TODO](TODO.md)、[战斗后续议题](docs/battle-runtime-refactoring-backlog.md) |

专题文档描述职责、协议和设计取舍；完整类型、字段和命令实现以对应源码及测试为准。
