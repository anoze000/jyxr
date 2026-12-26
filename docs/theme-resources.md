# 高级主题资源 1.0

[简单主题](theme-parameters.md) · [字体包](fonts.md) · [媒体索引与语言回退](media-index.md) · [启停与缓存](media-publishing.md) · [主游戏和扩展](launcher-and-title.md)

## 最小例子：为一套主题提供纸张底图

把下列目录作为普通扩展安装。图片放在 `assets/art/ink/paper.png`。主游戏也可以提供相同的两份数据表，在自己的清单中添加所需能力即可。仅使用现有文件和脚本样式参数时先查简单主题，勿为了改字号新增扩展。

**mod.json**（`river` 换成主游戏 ID）：

```json
{
  "id":"paper-art","name":"素笺","version":"1",
  "type":"addon","saveImpact":"none","dependencies":["river"],
  "capabilities":[
    {"id":"ui.theme-resources","minVersion":"1.0"},
    {"id":"media.index","minVersion":"1.1"}
  ]
}
```

**data/media-index.json**：

```json
[
  {"kind":"texture","key":"ink/paper"}
]
```

**data/ui-themes.json**：

```json
[
  {"id":"ink","kind":"advanced","version":"1.0","resources":{
    "paper":{"kind":"image","key":"ink/paper","required":true,"expose":true}
  }}
]
```

启用并成功装配后，主题 `ink` 有一个资源槽 `paper`。页面可按用途取它；额外公开后，简单主题可在当前主游戏中引用 `"texture":"theme:ink:paper"`。安装、启用、选择主题是三件事：装配只提供资源，页面使用和主题选择由各自的入口决定。未接入的页面仍用原样式。不要为试验直接改原版目录。

## 资源种类与限制

| kind | 所需媒体索引 | 其他字段与显示方式 |
|---|---|---|
| image | texture | 整图拉伸，保留透明通道，可作装饰层 |
| icon | texture | 等比居中，供指定状态的图标使用 |
| ninePatch | texture | 必填 `"borders":[5,4,7,6]`，依次为左上右下，每个为 0～16384 的整数。每个实际可用地区图及默认图都必须留有正宽高的中心区域。 |
| tile | texture | 按原尺寸平铺 |
| animation | frames | 必填 action、direction，与媒体键一同精确匹配；loop 默认 false，按每帧 ms 和 x/y 播放。缺可选帧保留时间，全缺则跳过。 |
| sound | audio | 短提示音，沿用 SFX 开关和总线，默认语言链，每个页面媒体实例使用一个通道 |

- 主题文件为 UTF-8 JSON 数组，最多 2 MiB，每包 1～128 套，同包 ID 唯一；每套 1～1024 个资源槽。主题和槽名均用简单主题的 ID 规则，区分大小写。只接受公开字段，无重复键、注释和尾逗号。不能在此登记脚本、动态动作、控制逻辑、字体或自定义目录。
- 提供主题声明的包必须自己必选 `ui.theme-resources` 1.0。每个 key 都须在有效组合的媒体索引中按用途登记；供图与声明可分属不同包。自己提供媒体索引须声明 media.index，有语言变体须至少 1.1。引用其他包提供的键应在 dependencies 中列明，需固定版本时加 dependencyVersions。
- `required` 默认 false。槽必需时，默认链或所有帧均须有可读来源，只有地区变体不够。媒体索引自己的 required 也独立生效。有效键缺可选文件时有媒体诊断，缺图保留说明，缺音跳过。未登记或类型不符、边距非法均属声明错误，不因资源可选而放行。
- `containsText:true` 只用于整图、图标或九宫格。传入一个本页独享的叠字标签后，图片命中才隐藏该标签；切语言时原位换图，缺图或释放后恢复原可见性。按精确语言 → 父标签 → 默认图 → 默认备用图选择。整个槽的每个可用版本（含备用图）都须遵守相同的带字约定。
- `expose:true` 仅用于必需且不带字的 image、icon 或 sound，默认不公开。仅有效组合的胜出声明可以向主游戏公开 `theme:主题ID:槽名`，不传文件路径，不覆盖 builtin 别名。独立的 ThemeCheck 没有游戏装配环境，只能校验内置别名。停用或新胜出层未公开时重新校验；不要在切包后使用旧的导入器。
- 例如 `"bell":{"kind":"sound","key":"audio/ink/bell","required":true,"expose":true}` 须有对应 audio 索引和资源，供[简单主题反馈](theme-parameters.md#分层状态和局部撤销)的 `sound` 引用。贴图和声音使用独立类型，互相不能替代。

## 同名冲突、停用与重启

1. 只有已启用的组合参与装配。主游戏先加载，扩展按启动器给出的依赖有效顺序加载。由主游戏 officialAddons 标记的扩展记作 DLC，类别本身不提高优先级。例：主游戏提供纸张和铃声，DLC 与社区 MOD 都只换纸张；后者胜出，铃声继续来自主游戏。调换两个无相互依赖的扩展，纸张随顺序变化。
2. 同主题 ID 按槽合并，同名槽以后包整项替换并记录警告，类型必须一致，不能降低必需性。不同主题请用不同 ID。媒体键本身的替换、同路径文件覆盖另按媒体索引规则处理；建议文件和键使用作者前缀以免意外影响其他已用该键的画面。
3. [主题目录](../src/Game.Content/Themes/ThemeResourceCatalog.cs) Sources 记录包 ID、包版本、类别、前置依赖、有效次序与文件位置。History(theme, slot) 逐层列出写入，Find 返回胜出项；装配报告按 `History("theme","ink:paper")` 反查。再查 MediaIndex.Resolve 或 Frames，DeclaredBy 是媒体声明包，Source 是实际命中的文件及供图包；挂载资源只给 res:// 路径，无法凭它确定具体 PCK。
4. 停用和换序时从有效包集重建。普通外部文件同路径更新后重新装配，旧的成功与失败缓存一起退役。候选有错时不切换当前会话，不改回用户已写到磁盘的文件。PCK 内容、顺序、来源或路径发生变化时须重启；重启前运行中的目录仍代表旧组合。首次挂载中途失败也须重启。
5. [宿主绑定](../src/Game.Godot/Resources/ThemePageMedia.cs)由页面在入树后显式创建，AddImage 返回不拦截鼠标的绘制层，位置与尺寸由调用处设置；PlaySound 只负责提示音，不提交业务。离树、会话或场景失效、切包或主动 Dispose 时撤去图层、订阅、动画和提示音。仅隐藏并复用的页面在关闭时应主动 Dispose。页面刷新使用当前 AssetResolver.Media 对应的目录，不允许在新组合中继续使用旧引用。
