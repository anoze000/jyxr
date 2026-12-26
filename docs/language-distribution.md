# 语言包发布、导入与可选加密

[语言文件和加载顺序](language-packs.md) · [提取、还原与更新](localization-tools.md) · [命令行](../tools/Localization/loc.py)

独立译者可把公开模板目录直接传给 `check`，分母只有获准公开的键；传作者工作目录则检查整包。两者不能互报覆盖率。见[原版简繁与译包升级示例](original-bilingual.md)。

## 选用哪种交付方式

|形式|发布目录|玩家和译者能做什么|
|---|---|---|
|明文（默认）|语言清单、登记的 UTF-8 分册，独立译包另有源文指纹|直接打开分册改字，保存后重新装配。适合协作、玩家自修和普通发布。|
|普通打包|仅 `language/book.jyl`|压缩并校验完整性，减少散文件。无需密钥；校验值不能证明发布者身份。|
|可选加密|同名文件，授权文件另交|需要与**提供者 ID** 对应的授权。可以分别给主游戏和独立译包选择不同形式。|

三种形式都保留包根 `mod.json` 供启动器识别。同一个包只选一种，打包和加密对整个 `language/` 生效。脚本、JSON 中保留的原值、内联模板、字幕资源、媒体和其他目录不在保护范围。客户端获得授权后能读取正文，不保证绝对保密。保留明文源包、授权备份和逆转账；提取和修订从作者明文版开始。

## 作者：发布主包或授权部分条目给译者

在 JYXR 仓库根目录用项目指定 .NET SDK 编译一次，命令使用 Python 3.14。每个输出目录须全新并位于输入目录之外。以下假设 `mods/river` 是有必选 `text.languages`、已绑定语言键的作者包；用 F88 转换时改用 `copy/package`。版本示例：主包 `2.1`，独立译包 `1.0`。

```powershell
dotnet build tools/Localization/Localization.csproj
python -X utf8 -B tools/Localization/loc.py publish mods/river release/plain --format plain
python -X utf8 -B tools/Localization/loc.py publish mods/river release/packed --format packed
python -X utf8 -B tools/Localization/loc.py keygen river author-keys
python -X utf8 -B tools/Localization/loc.py publish mods/river release/protected --format encrypted --keys author-keys
```

- 内容包命令仅输出 **language 目录**。制作发行副本时将其他正式内容和原 `mod.json` 放进副本，再放入选中的整个语言目录。检查副本里没有其他语言底稿。别把 `book.jyl` 叠加到明文目录。不要发布 `author-keys` 工作目录。普通 addon 或官方扩展自带文案也按此办理。
- `keygen` 仅首次使用，已有文件会拒绝覆盖。授权文件名为 `jyx-river.key`（32 字节二进制）。通过单独渠道将对应文件交给获准使用者。改变密钥后需要重新发布，并告知玩家同步更新；同一安装目录、同一提供者一次只能用一把。不要写入翻译模板、MOD、存档、设置、日志或源码管理。
- 为译者另建 `allow.json`，键必须存在于提取账，值为作者准备公开的简短说明（可空，每条最多 1,024 个字符）。逐键核对原句、引用、变量及说明本身是否允许公开。例：

```json
{"prompt":"渡口问路，保留人名占位。","road":"行动选项。"}
```

```powershell
python -X utf8 -B tools/Localization/loc.py extract mods/river work
python -X utf8 -B tools/Localization/loc.py template work allow.json public
```

已有同期工作目录时直接用第二条。只交付 `public/`：默认语言的 `public.yml`、公开清单、`context.json` 和所选键的 `sources.json`。不复制源注释、文件位置、上下文表、完整 index 或逆转资料。模板的版本取目标 **mod.json** 版本；不要拿目标内部分册版本当依赖。模板约束工具的导出与制作范围，不是在线许可或数字签名系统。

## 译者：只用公开模板制作独立译包

在新目录 `hant` 放一个或多个 UTF-8 `.yml`，同一语种每个键最多出现一次。可以只译部分条目，保留变量、结构及引用。例：`hant/story.yml` 仅写一行 `prompt: "{hero}，往何處去？"`。不要把其他语种、待核草稿和原文放在译文目录内。

```powershell
python -X utf8 -B tools/Localization/loc.py addon public hant my-translation --provider river-hant --name 渡口繁中 --version 1.0 --tag zh-Hant
python -X utf8 -B tools/Localization/loc.py publish my-translation release/river-hant --template public --format packed
```

译者无需主游戏数据、未公开原文或主包密钥。若已有作者授权的完整目标包，可在 **publish** 时改用 `--target 目标包目录`；被加密的目标还需 `--keys`。译包也可用 `plain`，或为 `river-hant` 单独生成密钥后使用 `encrypted --keys author-keys`（选项写作 `--format encrypted --keys author-keys`）。

独立译包输出是完整的纯展示 addon，包含 `mod.json` 和 `language/`。它只声明 `text.translation`、`saveImpact: none`，锁定一个目标 ID 和版本。多个目标分别做包。更新后若原文改变，先按新模板校对，再生成新译包。发布检查拒绝对照目标已过期的译文，安装时同版改文会在返回值 `stale` 计数，装配时逐条跳过。

## 玩家：安装、排序、卸载

1. 确认目标包已在游戏根的 `mods/`，版本与译包要求一致。将独立译包放在 `mods/` 之外。若某包加密，先将该提供者的授权文件放在游戏根 `launcher/language-keys/`。例如加密主包配加密译包时，分别需要 `jyx-river.key`、`jyx-river-hant.key`。
2. 用配套工具执行以下命令，最后一项换成含 `mods` 的游戏根。它核对来源和同盘临时副本，再把新目录改名为 `mods/<译包ID>`。只导入独立译包，不覆盖旧版、不自动启用、不改启动器配置。无需编译 Godot。没有开发工具时也可将已核对的完整译包复制到新的同名目录，随后由启动器装配检查；手工复制没有工具的预检与提交保护。

```powershell
python -X utf8 -B tools/Localization/loc.py install release/river-hant 'D:\Games\JYXR'
```

3. 重新扫描或重启启动器，选主游戏，先启用依赖的内容包，再启用译包，调整顺序并应用。检查语言窗口的目标、覆盖和过期数。同一级语言中后加载的有效译包优先；先找精确语言，再找父级，仍缺时按原规则回退。调序后重新应用，修改明文也需重新装配。游戏内 F8 只能切到已装配的语言。
4. 停用后确认恢复下一有效来源，再退出，将译包整个移到 `mods` 外，重启或重新扫描。换新版前备份旧版及其所需授权，安装失败可原样放回。它不改变玩法档案的身份。主包自己的语言目录随主包管理。

|提示|处理|
|---|---|
|目标缺失、版本不合、能力不支持|核对目标 ID、`dependencyVersions` 和引擎版本，重新取得对应版。安装只核对目标和语言声明，全组合仍由启动器核对。|
|缺少或无法读取授权、认证失败|核对文件名、提供者和本版授权，重新取得完整件。不要重新生成密钥代替原授权。|
|校验、长度、格式、混放或未声明文件错误|取回完整发布目录；发布前移出备份、草稿和多余文件。不拼接旧分册与新包。|
|占位、未知键、过期|按诊断的提供者、分册及行号校对当前模板；先移出问题译包再启用。|
|输出已存在|先停用并移出旧包，或另选全新输出目录。|

## 格式与读取边界

[发布件读取实现](../src/Game.Content/Loading/LanguageBundle.cs) 使用带版本的单文件封装（v1）。绑定提供者 ID、包版本、可选依赖 ID 及版本；内容含原清单、已登记分册和译包源指纹。普通版使用 Brotli 和 SHA-256，加密版使用 Brotli、.NET AES-256-GCM，每次发布随机生成 12 字节 nonce，16 字节认证标签。单包解压后文件合计上限 32 MiB（含清单和指纹），分册、条数、字节、路径限制沿用[明文规范](language-packs.md)。运行时在内存读取，保留分册路径和行号，不生成明文解包目录。此格式不处理其他资源，也不向作者提供执行代码的入口。
