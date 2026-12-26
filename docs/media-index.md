# 媒体索引与缺失回退

在提供 `data/media-index.json` 的包中声明 `"capabilities":[{"id":"media.index","minVersion":"1.0"}]`。只提供普通图音文件的覆盖包沿用旧装配协议。纯表现可声明 `"saveImpact":"none"`。每包独立检查，不能借其他包的声明。

[声音绑定](sound-bindings.md)通过 audio 键配置场景播放列表、人物语音、技能和状态音效。[高级主题资源](theme-resources.md)可按用途绑定 texture、frames 和 audio，支持九宫格与多语言带字图。

## 同一键的带字图片和译音

提供下列索引的包必选 `media.index` **1.1**。普通主游戏或媒体扩展可以提供资产，纯 `text.translation` 译包仍只装文字。游戏内容继续引用 `letter/seal` 或 `audio/boat/welcome`：

```json
[
  {"kind":"texture","key":"letter/seal","required":true,
   "locales":{"zh-Hant":"letter/seal_hant","zh-Hant-TW":"letter/seal_tw"}},
  {"kind":"audio","key":"audio/boat/welcome","fallback":["audio/boat/default"],
   "locales":{"zh-Hant":"audio/boat/welcome_hant"}}
]
```

原图可放 `assets/art/letter/seal.png`，繁中图放 `assets/art/letter/seal_hant.png`。语音例见[逐句绑定](sound-bindings.md#逐句配音)。`locales` 仅适用于静态 texture 和 audio，提供 1–64 个语言到单个媒体引用的映射。语言沿用[语言包](language-packs.md)的规范化；别名重复、未知资源 ID、错误用途或越界路径拒绝装配。各项是文件或资源表 ID，不会递归查另一条索引。后包覆盖时整项替换，包括语言表。

1. 在每个语言候选内按下文的来源顺序找可读文件；按确切标签、父标签、原键、原键的备用项取首个有效来源。例如台湾图坏了先查繁中图，不猜测其他地区。语言候选可缺，`required` 仍要求默认链本身可用。书信插图全缺时保留正文或图注，高级文本图标用文本替代。诊断的语言行只说明该候选，最终选择的 Locale 为空表示默认链。
2. 标题和地图按实际游戏文字语言取图，已打开的画廊和书信就地换图；高级对白图标取开句时字幕语言。配音语言只影响 voice；同键作音乐或音效时仍取默认链。选择语言不会扫描磁盘。外部文件改动后在启动器重新扫描并应用组合；这会重新装配、清除旧命中和失败缓存。先保存游玩进度。PCK 来源、顺序、路径或内容改变须重启客户端。已挂载的两种资源之间切换无需重启。

## 基础索引与帧序列

```json
[
  {"kind":"texture","key":"head/ferryman","fallback":["head/spare"],"required":true},
  {"kind":"audio","key":"audio/arrival","fallback":["audio/bell"]},
  {"kind":"video","key":"video/prologue"},
  {"kind":"combatant","key":"boatman","fallback":["fisher"]},
  {"kind":"skill","key":"rain"},
  {"kind":"frames","key":"boatman","action":"idle","direction":"left","frames":[
    {"image":"ferry/01","ms":120,"x":-2,"y":4},
    {"image":"ferry/02","ms":80,"fallback":["ferry/01"]}
  ]}
]
```

- texture、audio、video 的 key 和备用项使用[有效资源 ID 或已有路径](mod-data-patching.md#外部静态图片)。ID 先查补丁后资源表，未知 ID、错误用途、越界路径在装配时拒绝。希望图片可缺时填合法路径或先定义 ID。combatant 和 skill 指向已挂载的 animation/combatant 与 animation/skill 子目录，依次尝试 .tres 和 .res。
- 每次先查主引用，再按 fallback 依次查至多 16 个独立引用。每个引用先按后包到前包查外部资源，包内按扩展名次序，再查 res://assets。显式后缀只查该文件。备用项不会递归展开另一条索引。原始引用的有效文件优先于任何备用项。
- 必需项 required 为 true 时，所有候选缺失或无法解码会拒绝启用。默认可选，缺失会记录声明包、文件、项号和候选；无可用图时背景隐藏，音效跳过，已声明的可选视频不等待播放器。未登记视频沿用原错误约定。索引不改变游戏状态。
- frames 按键、动作和方向精确取整段（三者均不能含 /），1–4096 帧，ms 是 1–60000 的整数，x、y 是像素锚点偏移（默认 0）。每帧独立写图和备用项。缺可选帧保留空位、时长和原序号；必需序列逐帧检查。没有该方向返回空序列。[战斗外观与技能特效](battle-visuals.md)可按时点、方向和锚点播放索引帧。未配置时沿用原动画库。
- 同一包的同用途同键（序列还包括动作和方向）不可重复；后包替换整项并告警，不拼接旧帧，不得降低旧项的必需性。供图包不必是声明包。加载报告 History("media", "frames:boatman/idle/left") 保留声明来源；实际索引的 Source 给出命中包、文件和从 0 开始的候选序号。挂载资源只报告 res:// 路径，无法推定由哪个 PCK 提供。Frames 和 LoadFrame 的帧号从 1 开始。
