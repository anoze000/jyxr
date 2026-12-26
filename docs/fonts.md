# 字体与阅读偏好 · ui.fonts 1.0

[新增界面的默认组件与字库](visual-defaults.md)按页面选字；本页的作者字体协议、原有标题和阅读偏好仍独立生效。

[主题参数](theme-parameters.md) · [高级资源](theme-resources.md) · [语言](language-packs.md) · [阅读](reading-preferences.md)

## 只要随包字库

原创主游戏在自己的 `mod.json` 的 capabilities 里加 `{"id":"ui.fonts","minVersion":"1.0"}` 即可，不必写字体表。此时正文缺省选随包的 Noto Sans CJK SC Regular。旧包没有这项声明时继续沿用原有语言方案；独立扩展只改声明指向的用途。原版简中优先使用已迁移字形，缺字走既有系统候选及随包库；原版繁中优先用通过字形核对的本机中文字体，找不到时用随包库。无原版字体文件也能加载项目主题。启动器、语言草稿不继承游戏字体包。

## 最小字体包

新建 `mods/paper-fonts/`，把有分发许可的字体及其许可说明放在本包 `assets/fonts/` 下。下面的文件名、ID、用途各自独立；只改数字时可以删掉 paper 及其相关引用。作为主游戏内置时，把能力声明和字体表并入自己的包。

**mod.json**（`river` 换成主游戏 ID）：

```json
{
  "id":"paper-fonts","name":"书卷字体","type":"addon","version":"1",
  "dependencies":["river"],"saveImpact":"none",
  "capabilities":[{"id":"ui.fonts","minVersion":"1.0"}]
}
```

**data/fonts.json**：

```json
{
  "version":"1.0",
  "faces":[
    {"id":"paper","file":"正文字.otf"},
    {"id":"score","file":"Digits.ttf","fallbacks":["paper"],"expose":true}
  ],
  "routes":[
    {"use":"number","font":"score"},
    {"use":"title","font":"paper"},
    {"use":"title","target":"title.music","font":"score"},
    {"use":"dialogue","font":"paper","locale":"zh-Hant"},
    {"use":"document","font":"builtin.readable"}
  ]
}
```

玩家用正常扩展流程启用。数字先试 Digits.ttf，缺的中文按顺序取正文字.otf，再取引擎基础字库。不要求安装系统字体、制作 PCK。独立字体美化包只需重声明同一字体 ID 即可替换该 ID 所有引用；要依赖前包提供的 ID，应在 dependencies 中列明前包。

| use | 当前接入举例 | 可选 target 示例 |
|---|---|---|
| body | 游戏默认正文、回看、选项问题 | 省略、history:rich-text、choice |
| title | 标题按钮、作者导航、结算标题 | title、title.start、title.load、title.music、title.mods、navigation:ink-button、settlement |
| dialogue | 普通与高级对白，按当句字幕语言 | dialogue、dialogue.speaker、dialogue.body |
| option | 普通、醒目选项 | choice、choice.regular、choice.bold |
| hint | 悬浮说明和多层词条 | inspector、inspector.heading、inspector.body |
| document | 长文正文 | document、document.body |
| skill | 技能名、招式、奥义展示 | battle |
| number | 战斗飘字 | battle、battle:feedback |

目标名称查 [F93 目录](../src/Game.Content/Themes/theme-catalog.json)，仅允许游戏范围。当前由对应控件传入目标；目录存在不等于该页面已接入。新增页面需在接入时明确用途与目标。单句内逐段指定字体、字距、渐变见 [ui.rich-text 1.2 行内混排](reading-text.md#行内混排)。片段 font 使用字体表中的稳定 ID，不加简单主题的 font: 前缀；定义包须直接声明或依赖提供该 ID 的包。显式选字优先于用途规则，阅读区仍尊重易读偏好。

## 谁优先

1. 阅读偏好选“易读字体”时，阅读区使用随包字库。预览只改草稿，应用后按主游戏保存。选“跟随内容”或重置可恢复作者设置。标题和战斗数值仍按自己的设置。读取配置不改变剧情、存档和随机序列。
2. 按用途查：单控件／页内组件 → 所属页面 → 无 target。同一范围内先精确语言，再父语言，再无 locale；例如 zh-Hant-TW → zh-Hant → zh → 未指定。仅选字时，zh-TW、zh-HK、zh-MO 还查 zh-Hant；zh-CN、zh-SG 还查 zh-Hans。语言文件翻译顺序不受影响。用途未命中再查 body，最后用主游戏默认值。
3. 主游戏、DLC、MOD 按有效顺序装配。同 ID 的 face、同 target/use/规范语言的 route 后包整项替换，其他声明保留；同包重复拒绝。停用重建后恢复下层。运行中单改磁盘不会改当前快照，重新装配后才按新文件解码。按字节指纹在当次装配内复用；读入原文件与按需生成 Godot 字体分开。
4. 每个字体先自身，再深度优先展开 fallbacks，首次出现者优先，最后有 `builtin.readable` 补字。作者链不自动借其他系统字库。文件缺失或损坏有诊断并跳过；未知 ID、回退环、越界声明拒绝该候选，当前有效会话保留。所有候选都缺时按现有阅读备用文案或问号策略处理；没有接入该策略的原生控件可能显示缺字符。对自定义姓名和后装扩展应提供相应用字库。
5. 只有明确写 `expose:true` 的有效胜出声明可让简单主题在 game 范围导入 `"font":"font:score"`。导入器需传入当前 MediaIndex，切包重验。独立 ThemeCheck 只能看内置别名。字体文件名、系统路径、脚本、未公开别名不能从简单主题导入。

## 限制与核查

- UTF-8 JSON 对象，表 ≤256 KiB，每包最多 64 项 faces、256 项 routes，至少一项；不接受重复键、额外字段和注释。区分大小写，ID 同简单主题，保留 builtin. 前缀。file 为本包 assets/fonts 中单个 .ttf 或 .otf 文件名，不支持子路径、链接转向和字体集合。单文件 ≤32 MiB，组合内读取的有效文件总量 ≤128 MiB。每个字体最多 15 个不同的直接备用 ID，展开最多 16 项（自动兜底另计）。
- [目录](../src/Game.Content/Themes/FontCatalog.cs)的 Faces、Routes 按顺序保留声明，Find 看胜出者，Match 看用途与语言，Chain 看展开；装配报告 History("font","score")、History("fontRoute","title.music/title/") 追溯来源。资源解析用 [AssetResolver](../src/Game.Godot/Resources/AssetResolver.cs)，[FontLibrary.Trace](../src/Game.Godot/Resources/FontLibrary.cs) 按语言、用途、位置、UTF-16 偏移和码位给出首个覆盖的字体 ID 与来源。字形覆盖不能替代字簇塑形、像素及控件溢出检查。
- [Noto Sans CJK SC Regular 2.004](https://github.com/notofonts/noto-cjk/tree/Sans2.004/Sans/OTF/SimplifiedChinese) 由 Adobe 提供，原文件 16,437,364 字节。[版权说明](../src/Game.Godot/Resources/Fonts/Bundled/NOTICE.txt)和 [SIL OFL 1.1](../src/Game.Godot/Resources/Fonts/Bundled/OFL.txt) 随编译、发布复制。分发时确认成品附上两份可读文本，不得单独出售字体。Godot 项目用一份动态字库，关闭内置自动系统补字。SC 字形并非每个地区的本地字形；可依目标语言自带替代库。
- 本地原版两份字体内部均为 Microsoft YaHei 0.71，单份 1,839,412 字节，仅保留本地原版兼容；未据此取得独立再分发许可。制作独立发行物时从打包副本排除这两份原版字库及其缓存，核实最终资源清单。不要在开发树删除或替换原版素材。
- 首次交付保留完整随包库。静态剧情可按授权另做子集，须保留布局、标点与组合字符并检查保留名称、修改后许可及通知；动态输入、人名与后装 MOD 不能仅靠静态字符表。建议裁剪作者装饰字体，保留完整随包补字，再验证实际字形与按钮尺寸。
