# JYXR 1.0.0

**用同一个启动器运行不同的 2D 半即时制战棋 RPG。** JYXR 负责地图、剧情、角色成长、战斗和存读档。主游戏包提供世界、故事与资源；扩展包可以追加任务、修改规则或更换界面。

这是 **anoze000** 维护的 [JYXR](https://github.com/jyx-remake/jyxr) 分支，基于虹乡俗人及其他贡献者的 [`dcec8ee`](https://github.com/jyx-remake/jyxr/commit/dcec8eee44bc4fc778b9f70e07f3ca28e9fddb10)。本版以 Windows x64 为主要交付平台，使用 Godot 4.8 stable .NET 和 C# / .NET 11。

[安装游戏](#安装游戏) · [本版改动](#本版改动) · [制作游戏与模组](#制作游戏与模组) · [开发与运行](#开发与运行) · [进度与计划](#开发进度与计划) · [人类与 AI 的分工](#开发分工) · [许可与致谢](#许可与致谢)

**Windows x64 下载**：在 [Releases](https://github.com/anoze000/jyxr/releases) 中选择 `JYXR-1.0.0-windows-x64.zip`。另有源码包和 SHA-256 校验文件。

**启动器不附带《金庸群侠传 X》原版游戏包。** 首次打开时如果没有主游戏，「启动游戏」会置灰。已有主游戏 ZIP 请看[安装游戏](#安装游戏)；手上是 Windows 原版 1.1.0.6 客户端，请看[从原版生成主游戏包](#从原版生成主游戏包)。

![JYXR 空库启动器。右上角可导入 ZIP、打开模组目录、切换语言和管理主题。](docs/images/launcher.jpg)

*Windows 空库界面示意，基于阶段四实机截图更新了版本号和示例路径。*

## 安装游戏

1. 将 `JYXR.exe` 放进可写的独立文件夹并打开。Windows 单文件版已内嵌 .NET 运行时。如果手上只有源码，先看[构建 Windows 启动器](#构建-windows-启动器)。
2. 点击右上角 **「导入 ZIP」**，选择为 JYXR 制作的主游戏包。启动器会解压安装；只把 ZIP 放入 `mods/` 不会加载。已有解压目录时，点「打开模组目录」，放入游戏文件夹，再点「重新扫描」。
3. 在「主游戏」选择一款游戏，按需启用「官方扩展」和「社区模组」，点击 **「启动游戏」**。首次尝试可先选「仅主游戏」，确认能进标题后再逐个启用扩展。

安装后的目录示例：

```text
JYXR/
├── JYXR.exe
├── mods/
│   └── my-game/
│       ├── mod.json       主游戏清单
│       ├── data/          数据表与剧情
│       ├── assets/        图片、音频等
│       └── base.pck       本例使用的共享资源包
├── launcher/              启动器设置
└── userdata/              按主游戏 ID 分开存放的档案和存档
```

- **扫描不到游戏**：检查游戏文件夹下是否直接包含 `mod.json` 和 `data/`，清单类型应为 `game`。只有 `addon` 不能单独开局。GitHub 的源码 ZIP 和 Unity 客户端压缩包都不能当作主游戏导入。
- **能选游戏但缺少资源**：如果游戏使用了 `base.pck`，应把它放在对应游戏目录内，由 `mod.json` 的 `"packs": ["base.pck"]` 声明。更换已挂载的资源包后，按提示重启。
- **换版本或换目录**：先备份 `userdata/`。启动器按主游戏记住扩展顺序，不会将一款游戏的进度搬到另一款游戏。详见[游戏与模组管理](docs/launcher-and-title.md)和[资源切换](docs/media-publishing.md)。

### 从原版生成主游戏包

[JYXR Converter v1.0.0](https://github.com/anoze000/jyxr-converter/releases/tag/v1.0.0) 是独立的 Windows x64 转换工具。请下载 [JYXR-Converter-1.0.0-windows-x64.zip](https://github.com/anoze000/jyxr-converter/releases/download/v1.0.0/JYXR-Converter-1.0.0-windows-x64.zip)。已有兼容主游戏包的玩家可以直接导入。

1. 准备你有权使用的《金庸群侠传 X》Windows 原版 1.1.0.6，保留启动程序和旁边同名的 `_Data` 文件夹。转换器不提供原版客户端。
2. 解压转换器工具包，打开 `jyxr-converter.exe`，选择或拖入原版的 `金庸群侠传X.exe`。选原版目录以外的保存位置，点击「开始转换」。
3. 看到「ZIP 核对通过」后点击「定位 ZIP 文件」。回到 `JYXR.exe`，点「导入 ZIP」，只选择生成的 **`jyx-original-1.1.0.6.zip`**，不用解压。选中「金庸群侠传 X · 原版」，点击「启动游戏」。

安装完成后，游玩不需要 Unity 原版客户端或转换器。生成包采用简体中文，不迁移 Unity 存档，也不承诺其他版本或旧 MOD 可用。重新导入会整体替换 `mods/jyx-original/`，请先备份自改内容和 `userdata/`。未经授权请勿分发生成的游戏包。

### 版本与兼容性

本分支从 **v1.0.0** 开始独立编号。GitHub 标签、启动器显示和 MOD 最低客户端版本检查使用同一套版本号。上游版本号不代表本分支的兼容范围。

如果主游戏或任一启用的扩展声明 `"minClientVersion": "1.1.0"`，当前客户端 `1.0.0` 会拒绝启动该组合。遇到这种情况，请向作者确认适用的客户端和包版本。游戏包自身的 `version`、各项能力的 `minVersion` 和存档格式分别管理，见 [MOD 版本规则](docs/mod-data-patching.md)。

我们用自行转换并适配的主游戏包做过原版回归，尚未验证上游 `jyxr-base` 实包能否原样运行。依赖旧引擎内置训练奖励、随机角色等配置的包，需要按[迁移说明](docs/external-content-audit.md#内容包迁移)补齐数据。

## 本版改动

上游已经提供 RPG 核心、MOD 启动器、ZIP 导入、剧情转换与单文件导出。本分支在这些功能上继续开发，重点是让引擎能够独立交付，让作者通过内容包定义更多玩法。

| 方面 | 本分支的主要工作 |
| --- | --- |
| 独立构建 | 将特定游戏的配置、素材、真实存档和专用回归输入与公开工程分开。使用随包字体、自绘启动器图和独立测试样本。 |
| 游戏与扩展 | 按游戏记住组合，检查能力版本、依赖和冲突；作者可通过补丁调整数据，查看装配问题。 |
| 剧情与角色 | 扩展动态选项、任务续接和 NPC 记忆；跟踪同名角色的不同实例，以及技能、装备和临时效果的来源。 |
| 战斗 | 细分效果触发时机、伤害结算和濒死判定，扩展行动预览、AI 评分、连战继承和奖励归属。 |
| 交易与存档 | 支持联合支付、装备改造和付款中断恢复。旧档可在同一主游戏下升级并另存到新槽位。 |
| 语言与界面 | 启动器提供简体中文、繁體中文和 English。游戏可独立配置译文、字体、主题、页面和阅读偏好。 |
| 工具链 | 从 Godot 4.7.2 / .NET 10 迁移到 Godot 4.8 / .NET 11，提供无游戏包的 Windows 构建入口。 |

## 制作游戏与模组

想做一款独立游戏，在 `mod.json` 中设 `"type": "game"`，使用稳定的包 ID。想给现有游戏增加一段支线，创建 `"type": "addon"` 的扩展，声明对主游戏的依赖。两者都可以用 JSON 定义数据，在 `data/stories/` 下编写 `.story` 剧情，加载时由引擎编译。

| 我想做什么 | 从这里开始 |
| --- | --- |
| 创建主包、追加内容或改一条已有定义 | [清单、依赖与补丁](docs/mod-data-patching.md) · [内容包迁移](docs/external-content-audit.md#内容包迁移) |
| 编写对话、条件、任务和地图事件 | [剧情编写指南](docs/story-authoring.md) · [DSL 指令](docs/game-dsl-v3.md) · [NPC 记忆](docs/npc-memories.md) |
| 定义伙伴成长、商店或装备改造 | [成长与同伴](docs/mastery-and-companions.md) · [交易与改造](docs/payments-and-refining.md) |
| 设计技能、关卡和连战 | [效果链](docs/battle-effect-chains.md) · [战斗目标](docs/battle-objectives.md) · [场间继承](docs/battle-carry.md) |
| 制作翻译、字体包或主题 | [语言包](docs/language-packs.md) · [字体](docs/fonts.md) · [主题入门](docs/theme-authoring.md) · [作者模板](tools/ThemeKit/) · [界面预览](docs/ui-preview.md) |
| 迁移旧剧情 | [旧 MOD 迁移指南](docs/legacy-mod-migration-guide.md) · [剧情 XML 转换器](tools/StoryXmlConverter/) |

**旧版兼容范围**：`StoryXmlConverter` 只将剧情 XML 转成 `.story`。旧客户端的数据表、Lua 行为、场景资源和存档需要分别核对。一个包能够导入，只说明安装完成；实际数据和资源在启动时还会校验。

## 开发与运行

### 构建 Windows 启动器

准备 Python 3.11+、PowerShell 7、[.NET SDK 11.0.101](global.json)（允许同一功能带的更新补丁）、[Godot 4.8 stable .NET](https://github.com/godotengine/godot-builds/releases/tag/4.8-stable) 编辑器及同版 .NET 导出模板。首次构建需要还原 NuGet 包。

保留 Godot 编辑器同目录的 `_console.exe`，解压模板后找到 `windows_release_x86_64.exe`。在仓库根目录打开 PowerShell，把以下两个工具路径改为本机位置。`--work` 需要一个尚不存在、位于 `src` 之外的目录。

```powershell
python -B tools/BuildRuntime.py `
    --work ..\jyxr-build `
    --godot 'D:\Godot\Godot_v4.8-stable_mono_win64.exe' `
    --template 'D:\Godot\templates\windows_release_x86_64.exe'
```

构建成功后，取出 `..\jyxr-build\runtime\JYXR.exe` 即可。独立构建不需要主游戏、参考子模块或旧工程缓存。共享资源包、Android 配置与导出日志见[导出与发布](docs/exporting.md)。

### 从源码开发

使用 Godot .NET 导入 [project.godot](src/Game.Godot/project.godot)。解决方案在[仓库根目录](engine-free-rpg.slnx)，编辑器运行时也从仓库根读取 `mods/`。首次导入请用新缓存。简体中文 Windows 下无窗口导入遇到崩溃时，给编辑器指定 `--headless --language en --import`，不影响游戏语言。

公开测试使用仓库内的样本，在仓库根目录运行：

```powershell
dotnet --version
dotnet test engine-free-rpg.slnx
dotnet build src/Game.Godot/engine-free-rpg.csproj
```

普通 .NET 测试不覆盖实际窗口、输入和动画。涉及这些交互时，需要在 Godot 或导出版本中另行验证。

### 源码导航

| 位置 | 职责 |
| --- | --- |
| [Game.Core](src/Game.Core/) · [Game.Expressions](src/Game.Expressions/) | 角色、世界、战斗、规则、表达式与存档模型 |
| [Game.Content](src/Game.Content/) · [Game.StoryDsl](src/Game.StoryDsl/) | 内容装配、引用校验与剧情编译 |
| [Game.Application](src/Game.Application/) | 会话、业务操作、MOD 管理、存读档 |
| [Game.Presentation](src/Game.Presentation/) · [Game.Godot](src/Game.Godot/) | 界面状态、场景、输入、资源加载和演出 |
| [tests](tests/) · [tools](tools/) | 自动化测试、构建、转换与作者工具 |

深入阅读：[运行时架构](docs/runtime-architecture.md) · [战斗架构](docs/battle-runtime-architecture.md) · [运行时审计](docs/audit-runtime.md) · [上游待办处置记录](TODO.md) · [协作约定](AGENTS.md)

## 开发进度与计划

- **已完成**：以本地原版样本建立基准，补充回归，分模块审计和重构，扩展 MOD 接口，完成 Windows 独立启动器的构建与内容分离。公开仓库只提供独立样本，历史兼容记录限于当时的版本和已验证路径。
- **原版迁移**：已用独立 Rust 转换器生成主游戏包，在 JYXR 1.0.0 完成导入和重启验证。见[原版转换步骤](#从原版生成主游戏包)。
- **后续评估**：在保持现有界面和模组兼容性的前提下，研究专用 Godot 导出模板与发行体积优化。

## 开发分工

本分支采用人类维护者主导、AI 深度参与实现的开发方式。以下说明只涉及本分支相对上游的改动。

- **人类维护者 anoze000** 提出需求，提供本地对照资料，决定开发顺序、玩法取舍和验收标准。例如，先建立可玩的原版基准再分模块重构，选定启动器和游戏页面的视觉方案，并试用阶段性 Windows 构建。哪些改动合入、哪些内容可以公开、何时发布，由维护者决定。
- **GPT 6.3 Astra（通过 Codex）** 参与资料比对和方案设计，承担了大量代码编写、重构、排错、自动化测试编写与执行、构建脚本、内容审查和文档整理工作。这份 README 也由 AI 协助撰写。

人工试用和自动化回归覆盖的是具体场景，不能据此推断每一行代码都经过人工审查，或每款游戏都经过完整通关验证。反馈问题时，请说明客户端版本、主游戏与扩展版本、加载顺序、复现步骤和实际结果。

## 许可与致谢

感谢上游作者 **虹乡俗人** 及其他贡献者。**修改版：anoze000，2026-12-26**。主要改动见[本版改动](#本版改动)，内容来源与处理范围见[外部内容审查](docs/external-content-audit.md)。

引擎代码沿用 [GNU GPLv3](LICENSE)，允许按协议使用、商用、修改和分发。分发时请保留署名、版权和许可声明，标明修改及日期，并按协议履行提供对应源码等义务。在法律允许的范围内不提供担保。

四款随附字体采用 SIL OFL 1.1。第三方组件、主游戏、扩展及其素材适用各自的许可。可在启动器页脚打开「版权与许可」，或查阅[随包声明与素材来源](docs/launcher-licenses.md)。

JYXR Converter 在独立仓库维护，工具自有代码采用 MITNC-1.1（源码可用）。引擎和转换器的许可均不授予外部游戏内容的分发权。
