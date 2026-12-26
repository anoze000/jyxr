# JYXR 启动器 · 版权与许可

2026-12-26 修改版｜[上游 JYXR](https://github.com/jyx-remake/jyxr) 作者 **虹乡俗人**及其他贡献者。anoze000 在此版本中修改了启动器、主题和模组支持。引擎代码沿用 [GNU GPLv3](../LICENSE)，可按协议商用、修改、再分发；分发时保留署名、版权和许可声明，标明改动及日期，按协议履行对应源码等义务。法律允许的范围内无担保。上游链接只标识来源，不代替修改版对应源码。

## 玩家

空库也能打开页脚的「版权与许可」。左侧选条目，右侧可滚动、选取文字。Esc 或「返回」回到入口。可以在启动前读取已安装的主游戏、官方扩展和社区模组声明，不需要启用它们。按当前主游戏对扩展分类，当前主游戏排在最前，其他包按库顺序列出。引擎栏和当前主游戏提示独立显示。主游戏提示过长时悬停可看全文，窗口内也可读。

- 引擎页列上游、修改版和 GNU GPLv3 全文。第三方组件和字体另列，资源和内容适用各自条款。
- 选择包、换语言或重新扫描会更新提示。声明由内容方或本地安装者提供；没有声明、无法读取或版本不符时不推定开放授权。修改磁盘上的声明后重新扫描。查看声明不会提交组合、加载扩展代码、挂载 PCK 或改存档。

## 作者：随包的 legal.json

在包根与 mod.json 同级放可选 UTF-8 文件。这个文件只负责说明；不用修改 mod.json、申请能力或给加载器添加依赖。推荐随包 ZIP 一起安装。示例：

```json
{
  "notice": "本包的使用和分发条件见许可原文。",
  "copyright": "© 2026 示例工作室",
  "translations": {
    "zh-Hant": "本套件的使用和散布條件見授權原文。",
    "en": "See the license for terms of use and redistribution."
  },
  "licenseFile": "LICENSE.txt",
  "creditsFile": "署名.txt"
}
```

| 项目 | 规则 |
|---|---|
| notice | 唯一必填项。非空单行，最多 240 个 UTF-16 单元。放该包自己的简短提示。 |
| copyright | 可选，非空单行，最多 512 个单元。 |
| translations | 可选，仅替代 notice，限制相同。按启动器语言、父标签、notice 回退。标签按现有 LanguageTag 规范化，归一后重复视为无效。 |
| licenseFile / creditsFile | 可选，仅同目录文件名，基名仅字母、数字、下划线或短横线，以 .txt 结尾，含后缀最长 96 个单元。每件最多 512 KiB，UTF-8 非空纯文本，不接受目录、链接、脚本或网络地址。附件不可读时保留摘要并指明缺失件。 |

声明文件上限 32 KiB，严格 JSON；未知字段、重复字段、换行摘要或非法路径显示不可读。附件按字面显示，保留正常换行和制表符，不解释 BBCode 或文本模板。各包单独读取，不合并译包、不按最后加载者覆盖。无效声明不改变包是否可启动。参见[读取规则](../src/Game.Application/Mods/ModLegalNotice.cs)和[宿主界面](../src/Game.Godot/UI/ModLauncher/LicenseWindow.cs)。

### 已冻结的本地包

若不能改包，安装者可在包目录**旁**提供 `mods/<目录名>.legal.json`，例如 `mods/alpha.legal.json` 对应 `mods/alpha/mod.json`。结构同上，另必须写入 `manifestSha256`（该 mod.json 原始字节的 SHA-256，64 位十六进制）。附件仍位于包内。包内声明优先，损坏时不自动换用旁文件。旁文件只核对清单字节，不能证明作者身份、全部资源内容或授权真伪。安装或搬运该包时单独携带旁文件；它不属于空引擎。新包优先内置声明。

## 离线原文与图像来源

- [GPL 副本](../src/Game.Godot/Resources/Legal/GPL-3.0.txt) 直接取仓库 LICENSE；更新时同步核对。Godot 的许可、组件署名和组件条款读当前宿主 Engine.GetLicenseText、GetCopyrightInfo、GetLicenseInfo。
- [.NET MIT](../src/Game.Godot/Resources/Legal/DotNet.txt)：[Microsoft.NETCore.App.Ref 11.0.1](https://www.nuget.org/packages/Microsoft.NETCore.App.Ref/11.0.1) 的 LICENSE.TXT。[Parlot BSD-3-Clause](../src/Game.Godot/Resources/Legal/Parlot.txt)：[1.5.7 对应提交](https://github.com/sebastienros/parlot/blob/c268ebf6b794de6bb11d64661fd080e8fc379b9b/LICENSE)。更新依赖须同步核对。最终分发时另按实际二进制及附带组件核对第三方清单。
- [四款未经修改的字体](visual-defaults.md)使用 SIL OFL 1.1。随包 NOTICE、OFL 分别保留，窗口读程序集内的同源文本。
- 启动器自绘背景、印框、按钮纸纹及图标随本工程按 GPLv3 提供。[生成脚本](../tools/LauncherArt/paint.py)只用几何、固定种子噪声和色彩，不读外部图片或字体。Python 3.14、Pillow 12.3.0、NumPy 2.5.3，运行 `python tools/LauncherArt/paint.py 新目录`，比对输出与 src/Game.Godot/assets/launcher_art 六张图片。保留历史文件名与 UID，便于旧主题引用。游戏卡片海报来自内容包；游戏标题和其专用美术另计。
- [月门示例图](../tools/ThemeCheck/Examples/title-river/assets/art/river/moon.png)由[绘图脚本](../tools/ThemeCheck/moon.py)用 Pillow 绘制，图与脚本随项目采用 GPLv3。运行 `python tools/ThemeCheck/moon.py 新目录` 可在独立目录生成 `moon.png`。另见[汀月主题图样及字库](theme-art.md)。
