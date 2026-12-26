# 主题美术交接单｜汀月行舟

[制作流程](theme-authoring.md) · [底图与徽章](../tools/ThemeKit/tingyue/assets/art/riverfolio/) · [原创绘图源](../tools/ThemeKit/art.py) · [布局表](../tools/ThemeKit/tingyue/data/ui-pages.json)

## 先画空位，再画细节

按设计坐标量图，原点在画布左上，rect 为 **左、上、宽、高**。以下为本例尺寸，可以换比例；改动后一起调整 size、rect 和热区。contain 会等比缩放整张画布，勿把窗口像素或系统缩放后的坐标直接写回 JSON。

|文件或运行时内容|尺寸与位置|作画要求|
|---|---|---|
|river.png|1580×536，全画布|月与船留在左边，中央留暗色圆框，右侧留两枚徽章的位置。这张图也会在主题管理器缩小显示。|
|动态肖像|506,106,258,324|用 portrait 节点取当前人物，不把主游戏肖像画进底图。|
|动态姓名、等级|834,175,242,82 和 834,267,242,74|压低底纹反差，核对最长名字、标点和多位等级。|
|coat.png / coat_hant.png|1130,162,186,212|绛红衣甲，简繁分别写装备、裝備。动作 equipment。|
|sword.png / sword_hant.png|1340,162,186,212|青绿剑徽，简繁分别写武学、武學。动作 skills。|
|reeds.png|1780×172，另一个画布|背包题签区在 88,50,400,72，不烘焙标题。|

![装备](../tools/ThemeKit/tingyue/assets/art/riverfolio/coat.png) ![裝備](../tools/ThemeKit/tingyue/assets/art/riverfolio/coat_hant.png) ![武学](../tools/ThemeKit/tingyue/assets/art/riverfolio/sword.png) ![武學](../tools/ThemeKit/tingyue/assets/art/riverfolio/sword_hant.png)

- 背景先画、文字后画、热点居上。徽章交透明 PNG，保留一致外框和透明留白；本例 alpha=110，像素不透明度达到 110/255 才接收点击。不要让柔光连成一大块可点击区。试中心、透明角、两枚之间的空隙和 Tab → 回车。每个热点都配普通键盘按钮。
- 背包表头用暖金 #FFE1A0；信息性长文用高对比正文，避免把说明烘进图。缩到 960×540 看小字，放大字号看裁切。选中、不可用、聚焦须能靠边线或符号辨认，保留系统可读性选项。
- 资源键不带扩展名，使用作者独有的目录前缀。用 [media-index](media-index.md) 的 locales 关联同尺寸繁中图；带字槽声明 containsText。缺少语言变体会走媒体回退；必要图片仍须存在。原图、缩放版和遮罩要一起验。

## 字与授权

书法标题用 [Ma Shan Zheng](../src/Game.Godot/Resources/Fonts/Bundled/Brush/NOTICE.txt)，以 river.brush 注册。该字库缺「裝、備、學、隨、錄」等字，繁中标题整段走 builtin.readable，繁中徽章用[霞鹜文楷](../src/Game.Godot/Resources/Fonts/Bundled/Kai/NOTICE.txt)绘制。变量与正文不强制书法字体。切换简繁检查字形、基线、字宽、头像对齐和姓名留白。不要以能显示简体推断繁体也齐全。

示例图样与数据采用 GPLv3；随包只有一份未改动的 Ma Shan Zheng 字体，另按 SIL OFL 1.1 分发。文楷只用于绘图。换字库要核对嵌入、再分发和改名条款，随包保留来源、作者及许可全文。不要复制主游戏字体、立绘、音频或截图做独立素材。见[字库](fonts.md)和[声明文件](launcher-licenses.md)。

普通制包用现成图片即可。要复用绘图过程，另备 Python、Pillow 与 NumPy，从仓库根运行下列命令，目标为新目录。先比较简繁字形和透明边缘，再替换自己工程 assets/art 下对应的六张图。

```powershell
python -B -X utf8 tools/ThemeKit/art.py ../ThemeLab/art
```

交付美术附表建议每图一行：文件、原始尺寸、设计坐标、语言、用途、动作、透明阈值、键盘替代、最低分辨率、授权人和许可文件。保留可编辑源稿，设计稿和实机图分目录。
