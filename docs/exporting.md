# 导出与发布

项目主要支持 Windows 和 Android，已提供对应导出配置；其他平台也支持，但尚未配置导出流程。以下导出脚本在 Windows 环境运行。

## 独立构建 Windows Runtime

在 Windows x64 上准备 Python 3.11+ 标准库、PowerShell 7、[指定 .NET SDK](../global.json)、Godot 4.8 stable .NET 编辑器（含同目录的 `_console.exe`）及同版 Windows x64 发布模板。安装 .NET 所需的 NuGet 包或允许首次还原。在仓库根执行下列命令，替换两个工具路径，`--work` 指向尚不存在、位于 `src` 外的短路径：

```powershell
python -B tools/BuildRuntime.py --work ..\jyxr-clean-build --godot D:\godot\Godot_v4.8-stable_mono_win64.exe --template D:\templates\windows_release_x86_64.exe
```

成功后仅取 `..\jyxr-clean-build\runtime\JYXR.exe`，可放入新的可写目录启动。控制台列出 SHA-256。同一构建目录不能重复使用。失败时查看该目录的 `build.log`、`import.log`、`reimport.log`、`export.log` 及 `engine/export/windows-export.log`。中间产物和编辑器缓存留在该构建目录内。该入口仅针对 Windows。正式分发前须另核[署名、对应源码和第三方许可](launcher-licenses.md)。

### 输入和场景依赖

[构建入口](../tools/BuildRuntime.py)从配置、七个工程、宿主场景、引擎语言与主题、着色器、随包字体及许可、[六张独立启动器图片](../src/Game.Godot/assets/launcher_art/)和导出工具选取文件。复制前的相对路径与字节指纹见 `inputs.sha256`。不读取游戏包、示例数据、测试、存档、旧 art、animation、font 或 video 作为构建输入。新增资源种类时维护输入选择和版本控制规则，避免依赖本机的忽略文件。

冷导入先生成字体和图标缓存，再带全局主题复核。游戏场景可引用后装包内的资源：构建副本保留文本场景，外置引用按路径解析，去除仅在旧素材工程有效的资源 UID。否则导出器会提前尝试实例化场景，找不到纹理或动画。上述处理只发生在构建副本，沿用 Windows Base 单文件和内嵌 .NET 设置。不要把构建副本中的场景回写到源码。

### 安装主游戏

1. 空库能显示安装提示，启动按钮不可用。按下列结构将已准备的主游戏放在 EXE 同级的 `mods` 下：`mods/<包目录>/mod.json`、`data/` 和包所需的 `assets/`、`language/` 等。将主游戏的共享资源包也放在其包目录内，例如 `mods/<包目录>/base.pck`，并在清单中声明 `"packs": ["base.pck"]`。仅放在 EXE 同级不会加载。
2. 如用[包外许可声明](launcher-licenses.md#已冻结的本地包)，核对来源，再按最终安装清单原始字节计算 `manifestSha256`。不向空启动器添加某个游戏的声明。
3. 重新扫描或重开 EXE，选中主游戏后启动。运行时先挂载资源包，再载入游戏场景；更换已挂载的包按提示重启。缺少必要贴图或动画的内容仍须补足资源。旧字库不随 Runtime 交付，使用随包字体或内容声明的字体。

## 含内容工程的导出与共享资源

使用 [ExportGame.ps1](../tools/ExportGame.ps1) 导出本体或共享资源包：

```powershell
./tools/ExportGame.ps1 -Target Windows
./tools/ExportGame.ps1 -Target Android -TestSigning
./tools/ExportGame.ps1 -Target Shared
```

Windows x64 的 `ExportRelease` 由[宿主项目](../src/Game.Godot/engine-free-rpg.csproj) 的 `RuntimeFrameworkVersion` 固定内置 .NET 运行时为 **11.0.1**。首次发布需能从 NuGet 或缓存取得对应的 win-x64 运行时包。升级补丁时改此处并重新导出，核对 EXE 内 `engine-free-rpg.runtimeconfig.json` 的 `tfm`（`net11.0`）、`includedFrameworks` 和 `engine-free-rpg.deps.json` 的运行时包版本。安装新的共享运行时不会更新已交付的 EXE。

本体使用 `ExportRelease`，保留 csproj 中的 trimming 配置和 `project.godot` 中的版本号。Android 构建目录固定在 `export/android-build`，APK 输出到 `export/android/金庸群侠传XR.apk`。测试签名密钥保存在 `export/android/jyxr-test.keystore` 并复用，仅用于测试；无法覆盖不同签名的安装版本。正式签名不传 `-TestSigning`，在当前进程环境配置 `GODOT_ANDROID_KEYSTORE_RELEASE_PATH`、`GODOT_ANDROID_KEYSTORE_RELEASE_USER`、`GODOT_ANDROID_KEYSTORE_RELEASE_PASSWORD`。

使用 [Godot 4.8 stable .NET](https://github.com/godotengine/godot-builds/releases/tag/4.8-stable) 的编辑器和同版 `Godot_v4.8-stable_mono_export_templates.tpz`。将模板解压到独立目录，Windows x64 使用其中的 `templates/windows_release_x86_64.exe`。脚本会检查编辑器的 .NET 版本标识和 Windows 模板的文件版本。升级引擎时从空导入缓存重建 Shared 和 Windows，成套分发。

首次使用时，将 `tools/ExportGame.example.psd1` 复制为 `tools/ExportGame.local.psd1`，填写本机模板的绝对路径。本地配置已被 Git 忽略；不要将本机路径写入示例文件或导出预设。`Godot` 可以是 PATH 中的命令名或可执行文件绝对路径，默认命令为 `Godot_v4.8-stable_mono_win64.exe`。命令行的 `-Godot`、`-WindowsTemplate`、`-AndroidTemplate` 优先于本地配置；未指定目标平台模板时脚本会明确报错。

Godot 4.8 直接读取仓库根的 `engine-free-rpg.slnx`。脚本按仓库位置计算 `export/android-build` 的绝对路径，临时调整导出预设，结束时恢复预设；日志保存在 `export/<target>-export.log`。脚本不复制 MOD 或玩家存档，共享 PCK 仍需与对应 MOD 数据一起分发。

`global.json` 选择 CLI 使用的 SDK。Godot 4.8 的 `GodotPlugins` 自身以 .NET 10 为最低目标，默认 `LatestMajor` 允许其加载 .NET 11 宿主。导出脚本启动编辑器时临时清除 `DOTNET_ROLL_FORWARD` 覆盖值，随后恢复。手动启动时也请避免用 `LatestPatch` 把编辑器限制在 .NET 10。若机器还安装了更高主版本，编辑器可能选择该版本，可用 `--verbose` 核对其 SDK。

脚本以 `--language en` 避开本机简体中文环境下的无窗口 C# 工程启动崩溃。4.8 导出结束后若只报 `EditorSettings` 已释放、无法查询 `export/android/shutdown_adb_on_exit`，脚本会保留原始日志并检查退出码和新产物。

[导出预设](../src/Game.Godot/export_presets.cfg) 分为三项，输出路径相对于 Godot 工程根：

| 预设 | 默认输出（相对于仓库根） | 内容 |
| --- | --- | --- |
| `Windows Base` | `export/windows/金庸群侠传XR.exe` | 单文件 Windows 本体，内嵌基础资源 PCK 与 .NET 构建输出 |
| `Android Base` | `export/android/金庸群侠传XR.apk` | Android 宿主及相同的本体资源 |
| `Shared Resources PCK` | `export/shared/base.pck` | `assets/animation`、`assets/art` |

本体使用“导出所有资源”并以 `assets/animation/*,assets/art/*` 排除共用资源。PCK 使用“导出所选资源”（不逐项勾选），以相同通配符加入资源。Godot 的 `*` 匹配完整路径，包含子目录，不需要 `**`。PCK 排除 `.uid` 辅助文件，导入资源仍由 Godot 正常处理。新增这两个目录内的资源会自动纳入 PCK。`assets/font` 中的旧字库在所有预设中排除。`Resources/Fonts/Bundled` 中的字体及许可、启动器图片、shader、theme 和工程中的 video 随本体导出。

基础 MOD 的 `battle_bg`、`head`、`icon`、`item`、`map` 图片位于 `mods/<modId>/assets/art`，音频位于 `mods/<modId>/assets/audio`，发布时随 MOD 目录分发。已准备游戏资源的 Godot 工程可在 `assets/art` 中保留图集、UI 等资源及 `editor_samples` 下的三张编辑器样板图，继续纳入共享 PCK。外部图片支持 PNG、JPG、JPEG、WebP，音频支持 OGG Vorbis、MP3、WAV，可直接由游戏运行期加载。

PCK 预设借用 Windows 导出平台，保留现有纹理配置与 `extra_pck` 特性；编辑器中使用 **Export PCK/ZIP**，不要使用 **Export Project**。命令行使用上面的 `-Target Shared`，脚本会自动创建输出目录并调用 `--export-pack`。

Windows 本体启用 Godot 的 `binary_format/embed_pck` 和 `dotnet/embed_build_outputs`，并关闭控制台包装器，仅需分发本体 EXE。旧导出遗留的同名 `.pck`、`.console.exe` 和 `data_engine-free-rpg_windows_x86_64` 目录不属于新的发布产物，脚本不会自动删除它们。

发布时将同一份 `base.pck` 放入对应 MOD 目录，并在该 MOD 的 `mod.json` 中通过 `packs` 声明相对路径（例如 `"packs": ["base.pck"]`）。仅把 PCK 放在本体旁不会自动加载。`mods` 数据也需单独分发，静态图片随 MOD 的 `assets/art` 分发，音频随 `assets/audio` 分发。优先级见 [MOD 资源说明](mod-data-patching.md#外部静态图片)。Windows 的数据根为可执行文件目录，Android 为 `/storage/emulated/0/JYXR`。
