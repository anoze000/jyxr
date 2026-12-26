# MOD 内容扩展与数据补丁

## 当前扩展方式

项目通过 JSON 定义、`.story` 剧情源码、结构化数据补丁和 PCK 资源包扩展游戏。[启动器与标题菜单](launcher-and-title.md)支持主游戏指定官方扩展；主游戏与已启用的扩展均可单独配置标题样式和按钮。启动器选择一个 `type: "game"` 主 MOD，并启用多个 `type: "addon"` 扩展。主 MOD 的 ID 由作者指定；addon 可通过 `dependencies` 声明所需主 MOD 或其他 addon 的 ID。依赖先于使用者加载，用户排序必须满足依赖关系；缺失依赖、循环依赖或依赖另一个主 MOD 会阻止组合解析。

| 需求 | 当前做法 |
| --- | --- |
| 新增角色、物品、武学、地图等定义 | 在 MOD 的 `data` 中提供完整定义，使用新的稳定 ID |
| 共享条件、全局变量和上下文 | 必选 [ui.conditions 1.0](reading-conditions.md)，定义放在 `data/conditions.json`；状态声明沿用 `state.scoped` |
| NPC 经历与记忆 | 必选 [story.memories 1.0](npc-memories.md)，mod.json 的 npcMemories 声明事件、保留范围与持久身份 |
| 动态叙述与见闻 | [作者指南](encounters.md)：ui.rich-text 1.1 的 variants 放在高级文本片段；story.encounters 1.0 的独立候选池放在 `data/encounters.json` |
| 高级文本、条件片段、译文和词条 | 必选 [ui.rich-text](reading-text.md)，定义放在 `data/reading-texts.json`；基础 1.0、动态叙述 1.1、[行内混排](reading-text.md#行内混排) 1.2。动态读取必选 ui.conditions，指定片段字体必选 ui.fonts 1.0 |
| 待办、期限与行动提醒 | 必选 [ui.task-reminders 1.0](task-reminders.md)、ui.rich-text 和 story.flow，按任务阶段配置 `data/task-reminders.json` |
| 标题说明卷、书信、案卷与同页打听 | 必选 [ui.documents 1.0](reading-documents.md) 和 ui.rich-text，在 `data/reading-documents.json` 编排段落；剧情用 flow_document |
| 会话内回看对白、选择、报价与实得 | 在组合中声明 [ui.reading-history 1.0](reading-history.md)，记录随本次会话清除 |
| 文字渐显、轻颤、醉意摆动、传音和标点停顿 | 定义包必选 [ui.text-motion 1.0](reading-motion.md) 和 ui.rich-text，仍放在 `data/reading-texts.json` |
| 按钮条件、询问、具名流程与提交 | 必选 [ui.buttons 1.0](reading-buttons.md) 和 ui.rich-text，定义放在 `data/reading-buttons.json`；条件读取用 ui.conditions |
| 悬停、连续点查和多层说明 | 本包必选 [ui.inspection 1.0](reading-inspection.md)，作用于已启用的高级文本词条、按钮提示或信息面板。受限说明同时必选 ui.conditions |
| 选前报价、检定与自定义悬浮提示 | 可选 [story.previews 1.0](option-preview.md)，data/story-previews.json 按本包选项键绑定，要求 story.options，saveImpact 至少 gameplay |
| 剧情选项、键盘导航与锁定提示 | 必选 [story.options 1.0](story-options.md)，动态菜单按 data/story-options.json 绑定；saveImpact 至少 gameplay |
| 动态标题菜单与子页 | 必选 [ui.title 1.0](title-navigation.md)，在 mod.json 中声明 titleNavigation，引用 title 上下文的按钮 |
| 天赋说明、技能报价与选点预览 | 声明 [text.templates 1.0](rule-text.md)，使用 `data/text-templates.json`；纯显示可用 `saveImpact: "none"` |
| 本包明文语言文件 | 必选 [text.languages 1.0](language-packs.md)，在 `language/manifest.json` 列出按语言和模块拆分的正文，默认语言给出可译键集合 |
| 独立译包 | 仅必选 [text.translation 1.0](language-packs.md#独立译包)，纯展示 addon 锁定一个直接依赖及版本，按键和源文指纹参与语言选择；不加入玩法表、补丁和媒体装配 |
| 人物、装备、技能、行程列表和地图悬停 | 声明 [ui.panels 1.0](info-panels.md)，在 `data/info-panels.json` 选择字段、排序与条件 |
| 战斗读数、范围预览、日志与浮字 | 声明 [ui.battle.feedback 1.0](battle-feedback.md)，在 `data/battle-feedback.json` 配置读数和事件 |
| 角色动作、状态变身与技能分层特效 | 声明 [ui.battle.visuals 1.0](battle-visuals.md)，以 `data/battle-visuals.json` 绑定方向帧 |
| 场景音乐、战斗音效、对白和技能语音 | 声明 [ui.sound.bindings 1.0](sound-bindings.md)，以 `data/sound-bindings.json` 选择音频索引；逐句绑定需 1.1 |
| 演出时序、跳过和自动翻页 | 声明 [ui.presentation.timing 1.0](presentation-timing.md)，以 `data/presentation-timing.json` 设定时序 |
| 新增剧情 | 在 `data/stories/**/*.story` 中编写源码，语法见 [剧情源码编写指南](story-authoring.md)，指令见 [游戏内容 DSL v3](game-dsl-v3.md) |
| 修改已有剧情 | 在 `.story` 中提供同名段，按 MOD 加载顺序整体替换 |
| 修改已有 JSON 定义 | 使用 `patches/**/*.patch.json`，操作规则见下文 |
| 新增或覆盖内容字段引用的静态图片 | 放在 MOD 的 `assets/art` 中，支持 PNG、JPG、JPEG、WebP |
| 新增或覆盖音频 | 放在 MOD 的 `assets/audio` 中，支持 OGG Vorbis、MP3、WAV |
| 新增或覆盖动画、场景、主题、视频等 Godot 资源 | 导出 PCK，在 `mod.json` 的 `packs` 中声明相对路径 |
| 迁移旧版内容 | 按 [旧 MOD 迁移指南](legacy-mod-migration-guide.md) 更新源数据 |

### MOD 清单与目录

每个 MOD 位于数据根的 `mods/<modId>`，目录内提供 `mod.json`。清单必须包含 `id`、`name`、`version`、`type`、`dependencies`、`saveImpact`。例如，一个依赖示例主 MOD `tide-game` 的 addon：

```json
{
  "id": "example-addon",
  "name": "示例扩展",
  "version": "1.0.0",
  "type": "addon",
  "dependencies": ["tide-game"],
  "saveImpact": "gameplay",
  "packs": [],
  "assemblies": []
}
```

`saveImpact` 支持 `none`、`gameplay`、`structural`，主 MOD 必须声明 `structural`；存档记录加载组合，用于读档时的变更风险判断。玩家数据按主 MOD 隔离。数据根位置、启动流程与存档规则见 [运行时架构](runtime-architecture.md)。

主 MOD 必须提供 `data` 目录。PCK 路径相对于所在 MOD 目录，必须指向存在的 `.pck` 文件。PCK 按有效 MOD 加载顺序和各清单中的 `packs` 顺序加载，后加载的包可以覆盖相同资源路径。启动时先核对版本、装配 JSON 内容并建立会话，再加载 PCK、建立外部图片与音频索引、创建运行时节点。

可选 `minClientVersion` 匹配客户端的 `application/config/version`。使用 2–4 段数字，缺项按 0 比较（1.10 等于 1.10.0，大于 1.9.8），对所有启用的包及依赖生效。MOD 自身的 `version` 保持为不透明字符串。相同版本但存档影响级别发生变化时按较高等级提示。尚不执行 `assemblies` 中声明的代码。

发布时应同步清单、`data`、`patches`、外部图片 `assets/art`、音频 `assets/audio` 和清单引用的资源包。本体升级不会自动迁移 MOD。发现流程跳过无效清单；启动器记录问题并优先显示所选组合的错误。

Windows、Linux、macOS 和 Android 的启动器提供“导入 ZIP”，通过系统文件选择器选择压缩包，导入成功后自动重新扫描。导入器从 ZIP 根目录查找 `mod.json`，支持单个 MOD、多个 MOD 文件夹以及发布包中的 `mods/` 等多层外部目录。找到清单后，整个所在目录作为一个 MOD 导入到 `mods/<清单 id>`。外层目录的每个子目录都必须通向完整的 MOD。导入前先在独立临时目录解压并校验清单、数据目录和 PCK 引用，拒绝越界路径、符号链接和重复 ID。相同 ID 的 MOD 整个目录会被替换，旧版本中已删除的文件不会残留；玩家存档及设置不受影响。替换失败时恢复原 MOD，临时目录在正常完成或回滚后清理。

Android 启动器需要读写共享目录 `/storage/emulated/0/JYXR`。Android 7–10 需要授予存储读写权限，Android 11 及以上需要开启“允许管理所有文件”。授权后启动器会自动扫描 MOD 并启用 ZIP 导入。

### 依赖的包版本

主包最先加载，`dependencies` 为 `[]`。扩展按清单顺序先补齐传递依赖；同一包只装一次，独立扩展按选择顺序。不能缺包、成环、选错主包或手工传入逆序组合。清单同一字段不能重复。诊断中“甲 → 乙 → 丙”表示甲请求乙、乙请求丙，装配次序相反。

包版本是作者填写的标识。只在确实需要配套发布时给**直接依赖**加可选的精确限制，例如 `"dependencies":["bridge"],"dependencyVersions":{"bridge":"春季版"}`。键区分大小写，值须为非空字符串；`"1"` 与 `"1.0"` 不同。未指定按原 ID 解析。客户端最低版本 `minClientVersion` 另按数字比较（1.1 等于 1.1.0），能力版本按下节检查。依赖包提供的授权不能代替本包声明。

### 按包启用引擎能力

清单的可选数组 `capabilities` 声明当前包所需的原生能力。最小示例：

```json
{
  "id": "journey-workshop",
  "name": "远行工坊",
  "version": "1",
  "type": "addon",
  "dependencies": [],
  "saveImpact": "gameplay",
  "capabilities": [
    {"id": "party.transfer", "minVersion": "1.0"},
    {"id": "equipment.augment", "minVersion": "1.0", "optional": true}
  ]
}
```

- 目前提供 [`battle.modes`（战斗模式和入口）](battle-modes.md)（[1.11 奖励生成与可靠结算](battle-rewards.md)、[1.10 战斗统计与战果归因](battle-statistics.md)、[1.9 跨场携带与关间恢复](battle-carry.md)、[1.8 连续挑战](battle-series.md)、[1.7 AI 评分](battle-strategy.md)、[1.6 AI 候选](battle-candidates.md)、[1.5 控制权](battle-control.md)、[1.4 特殊胜负](battle-objectives.md)、[1.3 战场阶段与增援](battle-field-rules.md)、[1.2 随机阵容](battle-encounters.md)、[1.1 出战资格和布阵](battle-deployment.md)，兼容 1.0）、`party.transfer`（带装暂离和召回）、`equipment.augment`（银两追加词条）、`data.constants`（按类型读取常量）、`state.scoped`（分域状态）、`skill.sources`（装备借招）、`rules.sampling`（候选池和奥义抽样）、`data.tables`、`rules.context`、`rules.foundation`（[1.10 伤前推位、拆招与付内转移](battle-impact.md)、[1.9 冷却与提前补偿](battle-cooldowns.md)、[1.8 必需保护和预览](battle-guard-forecast.md)、[1.7 致命保护和复起](battle-defeat-rules.md)、[1.6 状态与驱散](battle-buff-rules.md)、[1.5 实扣、转移和吸收](battle-damage-settlement.md)、[1.4 分段伤害与血线干预](battle-damage-stages.md)、[1.3 范围、位移与目标快照](battle-space.md)、[1.2 技能预算](battle-skill-budgets.md)、[1.1 条件、筛选与分支](battle-conditions.md)，兼容 1.0）、`rules.windows`（[1.0 基础窗口](#分级表与规则声明)、[1.1 事件与战斗状态](battle-event-windows.md)、[1.2 效果链](battle-effect-chains.md)）以及 `story.flow`（[任务与交互](game-dsl-v3.md#任务续接与交互结果)，当前为 1.1，兼容 1.0；单项收支的一次键须声明 1.1）。`rules.permanentLimits` 1.0 允许永久转移基础上限，须本包必选 `rules.foundation` 1.5 且 `saveImpact` 为 `structural`。其余能力为 1.0。上述玩法能力启用时 `saveImpact` 至少为 `gameplay`。不声明时不会自动开启。包另有主包或扩展依赖时仍须填写 `dependencies`。
- 每项必须有 `id`、`minVersion`。版本是两个非负十进制整数，主版至少 1、无前导零；引擎与之主版相同、次版不低于要求才算满足。与客户端版本、包版本分别判断。能力键和可选的 `exclusiveGroup` 区分大小写，由字母（ASCII）、数字、下划线、连字符组成，点号可分隔非空段。同包不可重复声明同一能力；未知字段和重复字段报错。
- 缺少必需能力会阻止所选组合启动；`optional: true` 缺失时记警告，作者用 [能力查询和结果分支](game-dsl-v3.md#按包启用的剧情命令) 提供替代路径。只有可用的声明参与互斥，一个互斥键只能有一个声明占用。不同包可共同要求同一能力，除非明确设置了相同的互斥键。
- 能力随会话固定。启动时按覆盖后的有效剧情段检查新命令；使用命令的段所属包必须自行声明，即使其他包已开启该能力。可选调用要放在同一段内直接判断该 ID 和最低版本的 `if` 或 `elif` 真分支里。可以嵌套其他判断；组合布尔式、变量拼接以及对另一个段的调用都不能代替该声明检查。此检查面向 `.story`，调试调用等其他入口仍按会话注册表分发。声明不会执行外部代码。

### 常量定义与来源追踪

提供、修改常量或者在正式剧情中读取常量的每个包，都应在 `capabilities` 里添加 `{"id":"data.constants","minVersion":"1.0"}`（必需项）。例如 `data/constants.json`：

```json
[
  {"id":"stop.base","type":"integer","min":0,"max":100,"value":9},
  {"id":"stop.grant","type":"integer","value":{"ref":"stop.base"}},
  {"id":"stop.rate","type":"number","default":2.5,"value":0},
  {"id":"stop.active","type":"boolean","default":true,"value":false},
  {"id":"stop.title","type":"text","value":""},
  {"id":"stop.memo","type":"text","nullable":true,"value":null}
]
```

- 主包和扩展均可提供单一对象或数组。键区分大小写，建议加包前缀。完整定义同键冲突时装配失败；修改已有键应在扩展中声明提供包依赖，用格式 2 补丁。例：`{"op":"set","target":{"kind":"constant","id":"stop.base"},"path":["value"],"value":4}`。可先用 `test` 检查旧值。
- `integer` 为 32 位有符号整数，`number` 为有限双精度数。两者可配同类型的闭区间上下界；`boolean` 和 `text` 不做数字转换。缺少 `value` 才采用 `default`；两者都缺失报错。显式 null 需要 `nullable:true`，不会用默认值替换。错型、未知字段、非法上下界或未使用但错误的默认值均会阻止启动。
- `value` 和 `default` 均可引用同类型常量。按补丁后的最终定义解析，拒绝缺失目标、循环引用及超过 64 个键的链。结果只属于该次内容装配。见[剧情查询](game-dsl-v3.md#读取内容包常量)。
- 成功装配后，`loaded.Report.History("constant", "stop.base")` 依次返回定义与各次写入的包、文件、字段路径、动作和从 0 开始的操作序号。空路径表示整条定义，`test` 不写入。也可查询 `character`、`story` 或 `gameConfig`（ID 为 null）。来源记录不保存数据值或玩家状态。

### 离线裁决同名来源

在仓库根运行 `dotnet run --project tools/StoryXmlConverter -- --compose plan.json out-new`。只向尚不存在的目录输出。单文件转换命令仍按原方式使用。

```json
{
  "story":"appendActions",
  "resource":"first",
  "externalStories":["另包入口"],
  "sources":[
    {"kind":"story","file":"first.xml"},
    {"kind":"story","file":"second.xml"},
    {"kind":"resource","file":"resources.json"}
  ]
}
```

文件相对清单所在目录，先按清单顺序，再按文件内顺序裁决。剧情输入为转换器的 root/story XML，资源为带 id 的 JSON 对象数组。两类键分别判断，重复时缺省 `error`，可指定 `first` 或 `last`。仅剧情可用 `appendActions`：重复段的第一条须明确写 `allowAppend="true"` 或 `"false"`。为真时按序接入后续 action，仍只用第一条的 result；为假时忽略后续段。对保留的 story 类型结果检查目标，外部段须显式列出。输出包括 `decisions.json`（取舍原因、舍弃字段以及动作和结果数），按输入另有经编译检查的 `combined.story` 和 `resources.json`。资源业务字段和跨包引用仍需正式装配验证。不要把来源清单、报告和输入 XML 放入发布目录。正式 .story 的同名段仍按包序整体替换。

### 媒体索引与缺失回退

[media.index 1.0](media-index.md) 声明外部图音、已挂载资源、动作库和方向帧的来源顺序、必需性及备用候选。按语言选择带字图和配音需 1.1。纯表现包可用 `saveImpact: "none"`。下述路径与扩展名约定继续适用。
### 外部静态图片

角色头像、物品图片、技能图标、地图与战斗背景等内容字段统一通过 `AssetResolver.LoadTexture` 加载。例如，将文件放在 `mods/my-addon/assets/art/head/my_hero.png`，角色的 `portrait` 填写 `head/my_hero.png`，也可填写 `head/my_hero`。资源 ID 继续通过资源定义的 `value` 引用相同的相对路径。路径使用 `/`，大小写与文件名一致。

示例主 MOD 的 `battle_bg`、`head`、`icon`、`item`、`map` 图片放在 `mods/tide-game/assets/art`。发布前需确认各项素材的分发权限。系统面板、宝箱面板和两个训练小游戏的固定背景也通过资源 ID 加载，addon 可覆盖相应图片。

解析顺序如下。

1. 在有效 MOD 的外部图片目录中，从后加载的 MOD 向前查找。
2. 未写扩展名时，同一 MOD 内依次尝试 `.png`、`.jpg`、`.jpeg`、`.webp`。写明扩展名时只匹配该文件。
3. 外部图片没有匹配结果时，通过 Godot 资源系统查询原有图片和 `.tres`、`.res` 纹理资源。所有有效 MOD 的外部图片优先于已挂载 PCK 中的同引用图片。

外部图片目录可以包含自定义子目录。图片来源在启动时确定，纹理按实际来源复用。ZIP 导入会连同 `assets/art` 一起安装，无需增加 `packs` 声明。

强引用缓存采用字节预算 LRU，桌面默认 `256 MiB`，移动端默认 `128 MiB`，超出预算后按最近访问顺序淘汰。正在使用的纹理由界面继续持有，并可通过弱引用复用。超大单图正常加载，仅保留弱引用。缓存容量依据基础层尺寸和格式估算，完整的游戏纹理显存还包含其他资源持有者的占用。

解析与加载失败共保留最近 1024 条记录。覆盖文件损坏时记录加载失败，修复后从主菜单[重新装配](media-publishing.md)即可再次查询。

该入口作用于内容字段引用的独立静态图片。角色与技能动画的切帧、时序，以及场景直接引用的 UI 图片、主题和其他 Godot 资源，通过 PCK 提供。

### 外部音频

背景音乐、音效、技能音效和小游戏音效统一通过 `AssetResolver.LoadAudio` 加载。将文件放在 `mods/my-addon/assets/audio/theme.ogg`，内容中填写 `audio/theme.ogg`，也可填写 `audio/theme` 或使用指向该路径的资源 ID。支持自定义子目录，例如 `audio/bgm/theme.mp3`、`audio/sfx/hit.wav`。

音频按有效 MOD 顺序后加载者优先，同一 MOD 内省略扩展名时依次尝试 `.ogg`、`.mp3`、`.wav`。外部文件优先于 PCK 中的同引用音频，外部没有匹配结果时查询 Godot 已挂载资源。ZIP 导入会安装 `assets/audio`，无需增加 `packs` 声明。

外部音频按本次装配内的实际来源弱引用复用；不将文件路径注册为全进程音频缓存键。播放器持有当前资源，背景音乐循环与播放列表由 `AudioManager` 控制。示例主 MOD 将自有 OGG Vorbis 音频放在 `assets/audio`。替换外部文件后重新装配生效。

奥义开场的三组音效由主 MOD 或补丁在 `gameConfig` 中提供：`legendFemaleVoiceSfxIds`、`legendMaleVoiceSfxIds`、`legendEffectSfxIds`。省略某组只跳过该组播放。显式配置的组必须是非空数组，不能为 `null` 或含有空白 ID。

### 代码扩展边界

`assemblies` 字段目前仅解析和规范化路径，启动流程不加载其中的 DLL。项目没有 MOD initializer、独立代码插件 API 或 Harmony 加载流程；宿主启用 `EnableDynamicLoading` 不代表已经支持代码 MOD。内容作者应使用当前内置的剧情命令、条件与战斗效果类型；新增执行行为需要修改对应引擎实现。清单也不接受 `harmony` 字段。

实现入口为 `Game.Application/Mods` 下的清单、发现和加载组合解析，`Game.Content/Loading/JsonContentLoader.cs` 的内容装配，以及 `Game.Godot/Bootstrap/GameRuntimeBootstrap.cs` 的启动装配。

## 数据装配规则

运行时按主 MOD、依赖 addon、用户排序 addon 的顺序装配内容。每个 MOD 先注册 `data` 中的完整新定义，编译并装配 `stories/**/*.story`，再执行针对 JSON 定义的 `patches/**/*.patch.json`。补丁文件按规范化相对路径排序，文件内操作按声明顺序执行。

已有角色、物品、地图等 JSON 定义出现同 ID 完整定义时会中止加载。新增内容写入对应普通数据文件，修改已有 JSON 定义使用补丁。剧情使用下文的按段替换规则。

### 多个补丁修改同一目标

默认按装配顺序写入。完整定义不参加补丁间的竞争。两个包改不同字段、写相同值或追加不同 ID 可以共存。跨包改值时保留后值并告警，报告给出有效写入方、覆盖方、文件和操作序号。整对象替换也会检查发生改变的下级字段；列表按稳定 ID 跟踪，移位只改顺序。删除也是一次写入。来源历史不随覆盖而丢失。

作者可对 `set`、`remove`、`merge` 加布尔值 `"exclusive":true`。例如：

```json
{"format":2,"operations":[
  {"op":"set","target":{"kind":"constant","id":"bridge.toll"},"path":["value"],"value":7,"exclusive":true}
]}
```

这会拒绝其他包对重叠范围的写入，即使值相同、先后顺序颠倒或原作者又修改一次。作用仅限当前组合。整段 set/remove 保留整个子树；merge 只保留实际写入的字段。只检查旧值用 test；只允许一个机制提供者用能力的 exclusiveGroup。故事段按段替换，离线追加策略见上文，不使用 JSON 独占字段。

## Map 数据目录

Map 定义使用 `data/maps/**/*.json` 目录协议，不读取旧的 `data/maps.json`。主 MOD 必须提供 `data/maps` 目录，目录可以为空；addon 可以省略该目录。

目录会递归扫描，文件按规范化相对路径排序。每个 JSON 文件可以保存单个 Map 对象，也可以保存 Map 数组：

```text
data/maps/large.json
data/maps/small.json
data/maps/sects/tide-hall.json
```

文件路径只用于内容组织和错误诊断，不参与 Map ID。所有文件中的 `MapDefinition.id` 仍然全局唯一；addon 若要修改已有 Map，必须使用 `map` 补丁目标。

大地图使用固定的 `1920×1080` 逻辑坐标空间，不接受旧的 `800×600` 坐标，也暂不支持自定义逻辑尺寸。地点的 `position` 表示图标下方中点所落在地图上的地理锚点，不是图片左上角；坐标必须落在逻辑范围内。大地图还必须声明正数 `travelSpeed` 和指向自身已有地点的 `defaultLocation`；小地图必须省略这些字段或将 `travelSpeed` 写为 `0`。移动耗时按 `floor(distance / travelSpeed)` 计算。

```json
{
  "id": "world",
  "name": "World",
  "kind": "large",
  "travelSpeed": 22,
  "defaultLocation": "town",
  "locations": [
    {"id": "town", "position": {"x": 1098, "y": 717}, "events": []}
  ]
}
```

首次进入大地图时使用 `defaultLocation` 的坐标，之后每张大地图分别记忆自己的当前位置。`map('world', 'town')` 可显式从已有地点进入并更新该地图的记忆位置；当前不支持裸坐标或独立入口定义。

## 商店与物品交互

- 商店可设 `enableBuyback: true`，同次访问内按卖出价赎回，关店后清空。商品的 `requiredStoryId` 要求对应剧情已完成；`refreshDays` 为正整数，需同时指定 `maxClaims`，以游戏首日为起点按天数重置购买上限。缺省时沿用永久限购、无剧情锁和无回购。元宝定价用 `premiumPrice`，兑换元宝用对应奖励类型。
- 普通剧情物品（`quest_item`）默认由剧情持有或收取。若声明唯一效果 `{"type":"run_story","storyId":"对应剧情段"}`，则可选队员主动使用，剧情通过 `item_target` 读取目标。功能道具（`utility`）可配置唯一的 `forget_skill` 效果，主动遗忘资格和详情页一致。

## 剧情源码目录

剧情使用 `data/stories/**/*.story`，文件按规范化相对路径排序。MOD 装配后的脚本 ID 为 MOD ID 加上相对于 `stories` 的路径，去掉 `.story` 后缀，例如 MOD `inn-addon` 的 `stories/支线/客栈.story` 对应 `inn-addon/支线/客栈`。不同 MOD 可以使用相同文件名。单独调用目录加载接口时，脚本 ID 使用去掉后缀的相对路径。剧情执行与替换均使用文件内的段名。

加载器递归读取 `.story` 源码，每次加载时自动编译为类型化剧情模型。发布时携带源码文件。

- 每个 MOD 内的段名唯一，跨文件重复也会中止加载。
- addon 使用新段名新增剧情，使用已有段名整体替换该段。
- 多个 MOD 提供同名段时，后加载者生效，加载报告记录段名、双方 MOD 和源文件路径。
- 段替换只影响该段，原文件中的其他段继续参与装配。
- 最终生效段组成全局剧情目录，再统一校验跳转、调用和内容引用。

例如，addon 要修改基础 MOD 的 `客栈_问候`，可以在自己的任意 `.story` 文件中提供完整的新段。

```text
# 客栈_问候
掌柜：客官，今日茶水免费。
```

多个 MOD 修改同一段时需要协调加载顺序和完整内容。剧情变更统一通过源码段替换表达。

## 文件格式

```json
{
  "format": 2,
  "operations": [
    {
      "op": "merge",
      "target": {"kind": "character", "id": "主角"},
      "value": {
        "name": "新的名字",
        "stats": {"bili": 50}
      }
    }
  ]
}
```

支持以下目标：`battle`、`scopedBattleEffect`、`character`、`externalSkill`、`gameTip`、`growTemplate`、`internalSkill`、`legendSkill`、`map`、`worldTrigger`、`resource`、`sect`、`shop`、`specialSkill`、`item`、`itemTag`、`equipmentRandomAffixTable`、`buff`、`talent`、`tower` 和 `gameConfig`。

普通目标必须提供稳定 `id`，`gameConfig` 不提供 ID。

## 结构化路径

`path` 是从目标根节点开始的数组：

- 字符串表示对象字段。
- `{"id": "..."}` 表示从当前数组中选择具有该 `id` 的元素。
- 省略 `path` 表示操作整个目标。

```json
{
  "op": "merge",
  "target": {"kind": "externalSkill", "id": "回澜拳"},
  "path": ["formSkills", {"id": "回澜拳.落潮"}],
  "value": {"cooldown": 2}
}
```

ID 选择必须恰好找到一个元素；找不到或出现重复 ID 都会中止加载。它适用于任意由带 `id` 对象组成的数组，不需要为具体字段单独登记。无稳定 ID 的数组只能整体设置或使用 `append`、`prepend`。

## 对象和值操作

### merge

递归合并对象。没有声明的字段保持不变；标量、`null` 和数组替换原值。

```json
{
  "op": "merge",
  "target": {"kind": "character", "id": "主角"},
  "value": {
    "name": "新的名字",
    "stats": {"bili": 50}
  }
}
```

### set

设置或整体替换目标节点。最后一个路径段是字段名时允许创建该字段；中间路径必须存在。整体替换实体或带 ID 的数组元素时必须保留原 ID。

```json
{
  "op": "set",
  "target": {"kind": "externalSkill", "id": "回澜拳"},
  "path": ["formSkills", {"id": "回澜拳.落潮"}, "buffs"],
  "value": []
}
```

### remove

删除完整定义、story segment、对象字段或按 ID 选中的数组元素。不能删除 `gameConfig`，也不能删除身份字段。

```json
{
  "op": "remove",
  "target": {"kind": "map", "id": "大地图"},
  "path": ["locations", {"id": "白鹭洲"}]
}
```

### test

要求当前节点与 `value` JSON 深度相等，否则中止加载。它适合在依赖基础内容具体原值时显式保护兼容性。

```json
{
  "op": "test",
  "target": {"kind": "character", "id": "主角"},
  "path": ["name"],
  "value": "辛小舟"
}
```

`null` 始终表示 JSON null，不表示删除；删除必须使用 `remove`。

## 数组操作

### append 和 prepend

```json
{
  "op": "prepend",
  "target": {"kind": "gameConfig"},
  "path": ["initialPartyCharacterIds"],
  "values": ["许听澜"]
}
```

如果数组元素包含 `id`，操作完成后会检查 ID 不重复。

### insertBefore 和 insertAfter

在带 ID 的锚点前后插入新元素。新元素必须包含未被占用的 `id`。

```json
{
  "op": "insertAfter",
  "target": {"kind": "tower", "id": "雾中台"},
  "path": ["stages"],
  "anchor": {"id": "已有阶段"},
  "value": {"id": "新增阶段", "name": "新增阶段"}
}
```

### moveBefore 和 moveAfter

移动已有的带 ID 元素：

```json
{
  "op": "moveBefore",
  "target": {"kind": "tower", "id": "雾中台"},
  "path": ["stages"],
  "item": {"id": "要移动的阶段"},
  "anchor": {"id": "目标阶段"}
}
```

数组字面量仍表示整体替换，`[]` 表示清空。

## 冲突与身份约束

- 定义的 `id`、story segment 的 `name` 和按 ID 选中的列表元素 `id` 不能被修改。
- `item.category` 是反序列化判别字段，不能通过 `merge` 修改；需要整体 `set` 该 item。
- 不同 addon 修改同一字段时，按[多包补丁规则](#多个补丁修改同一目标)处理。默认后者生效，值改变时报告双方来源；任一方声明独占时拒绝重叠写入。
- 所有操作结束后，合并结果仍会经过完整的强类型反序列化、引用解析和仓储校验。

## 分域状态与抽样声明

在 mod.json 的 capabilities 声明所用能力 1.0。下列两个顶层字段分别要求必选 state.scoped 和 rules.sampling。示例为 id 等于 river 的扩展，片段需合入其清单；示例中的 `river-strike` 换成实际奥义定义 ID。

```json
{
  "states": [
    {"key":"claimed","type":"bool","initial":false,"scope":"round","writer":"story","version":1,"restore":"reject"}
  ],
  "legendRolls": {
    "river-strike":{"afterRoll":true,"steps":100,"inclusive":false,"drawFixed":false}
  }
}
```

- 状态键按包 ID 加冒号再加局部键。局部键为点隔开的非空段，每段只含 ASCII 字母、数字、下划线和短横。type 可取 int（32 位）、number（有限数）、bool、text。initial 必填且不能为 null。writer 为 story（本包生效剧情字面量写入）、rule（领域规则写入）或 title（仅允许本包授权的标题按钮提交 preference、session）。各域见[运行时架构](runtime-architecture.md#分域记录与会话边界)。
- version 为正整数；缺值读初值，不写盘。restore 缺省 reject，声明 reset 仅允许舍弃更低版本的旧数据，不提供自动转换。更改初值时留意仍未写过的键。重复键、错误域、错型、反向降级均会阻止不兼容记录进入新状态。
- legendRolls 的同一键只允许一个包设置；缺定义拒绝构造会话。优先级从高到低，同级沿用装配顺序。先判断起手和等级。afterRoll 为真时先投再验附加条件，否则先验。steps 为 0 时取连续值，2 至 1000000 时取 [0,steps) 整数再除以 steps。inclusive 决定中间概率用小于等于或小于。0 必败、1 必成，只有 drawFixed 才为它们消耗抽值。四项缺省分别为 false、0、false、false。未声明对应键时沿用原版判定。

## 分级表与规则声明

每个引入表、补丁或引用的内容包在 mod.json 的 capabilities 中按需必选，例如 `{"id":"data.tables","minVersion":"1.0"}`。另两项分别是 rules.context 和 rules.windows。旧包无需声明。data/rule-tables.json 是定义数组，format 2 补丁目标为 `{"kind":"ruleTable","id":"rainhall.tea"}`。合并后再解析，补丁沿用原有行 id 选择器。

```json
[{
  "id":"rainhall.tea","tags":["茶点"],
  "columns":{
    "silver":{"type":"integer","default":5,"min":0},
    "yield":{"type":"integer","default":1,"min":1},
    "factor":{"type":"number","default":1}
  },
  "base":{"silver":4},
  "rows":[{"id":"guest","from":2,"values":{"silver":3,"factor":3,"yield":2}}],
  "links":[{"id":"cook","kind":"character","target":"主角","group":"cooks","order":1}],
  "recipe":{"product":"月饼","mode":"batch"},
  "formula":{"start":"original","steps":[
    {"id":"cap","op":"min","value":3000},
    {"id":"scale","op":"mul","input":"column:factor"}
  ]}
}]
```

- columns：integer、number、boolean、text。必须给 default；nullable 明确允许空，min/max 只限数值。可写同型常量引用 `{"ref":"包.键"}`。级别从 0 起；from/to 默认 0 与 2147483647，includeFrom/includeTo 默认真。rows 按 priority 降序取唯一最高行；同优先级交叠拒绝。查不到值按行→base→default；不串读低优先行。数字列 inheritZero=true 仅把行里的 0 当继承，默认保留实值。
- links：id、kind、target 必填。按相同区间语法过滤，order 升序、同值沿声明顺序；group 分组、label 默认目标、weight 非负且默认 1，查询不会自行抽取。关联目标须存在；表引用禁止环和超过 32 层。表、行、关联键区分大小写，不用 /、~ 或首尾空格。
- recipe：material、product 分别指定不同的堆叠物品 id，可省略。保留列 silver、cost、yield、hp、mp 为非负非空整数，分别控制每件银两、材料数、产出数、基础气血与内力上限增量。材料和产物声明后各默认 1，其余默认 0。batch（默认）全部通过才扣；each 只成交可容纳的完整前缀；clip 仅单件，分别截到剩余成长空间。没有任何实际产出或成长时拒绝。费用只涉及本档。
- formula：从 original、current、actual、column:数值列 之一开始，1–32 步，id 唯一且避开 start。add/sub/mul/div/min/max 给一个 value 或 input；min 是上限，max 是下限。trunc 向零、floor 向下、ceil 向上、round 中点远离零，不带参数。动态空值、零除和非有限中间值拒绝，步骤不重排。
- rules.context：地图 events 中 repeatMode 为 once 时可指定 sharedCompletion 非空文本。不同地点用同一键表示同一次完成。由动作执行完成提交；业务拒绝若仅写结果变量而剧情正常结束，也算完成。收费业务用单独的一次键，勿以地图完成推断收款。
- rules.windows：type 为 hook 的词条允许 windowKey 和 exclusiveGroup。例 `{"type":"hook","timing":"BeforeActionStart","windowKey":"rain.signal","exclusiveGroup":"rain.bell","priority":20,"floatText":{"text":"雨歇"}}`。写入这些字段的定义包和补丁包必须声明。具体语义见[运行时](runtime-architecture.md#规则表与事件窗口)。新增 eventRule、OnDamageResolved 和 OnKillConfirmed 须本包至少必选 1.1；字段按补丁作者自己的清单核验，见[示例与限制](battle-event-windows.md)。写入 eventRule.chain 或 reaction_strike 须本包必选 [1.2](battle-effect-chains.md)；反击或追击需同时声明 continuation 所用的 rules.foundation。

## 通用规则基础 1.0

使用包在 mod.json 的 capabilities 必选 `{"id":"rules.foundation","minVersion":"1.0"}`。在 data/rule-bindings.json 写一个对象，以下数组按需给出。按包读取，目标引用指向合并及补丁后的定义。规则 id 在本次装配的所有绑定中唯一，不能靠加载顺序覆盖。同一属性且角色范围重叠的 order 冲突、引用缺失、字段重复或未知、同物品不同限制、同招不同预算都拒绝装配。不同包的权限逐包检查。没有该文件时无需写空对象。

|数组|一条记录的字段与含义|
|---|---|
|stats|id、stat、source、table、order；actor 省略表示全部角色定义，battleOnly 默认为 false，scaleCurrent 只用于战斗域生命或内力上限且来源不能是 buff。table 所属公式须同时声明 data.tables。|
|marks|id、group；book 指定非装备物品，bookLimit 和 storyLimit 默认 0 表示关闭对应途径，至少一条途径可用。两种途径都看同组总持有数。enableBook 默认 false，enableFirst 默认 true 只适用于剧情首项；exclusive 默认为 false，组内必须一致。|
|derived|id、source、skill 指向绝招，level 默认为 1；可选 actor、group、priority。非空组按 priority 降序、规则键升序选第一个生效来源，空组并存。|
|items|id 和 item 或 tag 二选一；user 是受用人来源条件，allowStorage:false 禁存。至少声明一项限制，不能放行原来禁止的操作。|
|pools|id、limit、products（shop 与 product 键的数组）。共享同一刷新周期；保留各商品自身的 maxClaims。每商品最多一个池。|
|budgets|id、skill，指向唯一外功、子招或绝招。可选 group、baseCooldown、reduction、categoryReduction、decayEvery、limit、counter、countFree、mpTable。使用 chargeAt、powerCost 须本包必选 [rules.foundation 1.2](battle-skill-budgets.md)。具体计次见[战斗运行时](battle-runtime-architecture.md)。|

source 或 user 写成 `{"kind":"mark","id":"tide_pass"}`。actor 不填 id；mark 须开启，talent 取角色候选天赋，equipment 匹配已装备定义，relation 的 id 是在队关系类型且须声明 rules.context。internal 需装备、external 需启用，两者可给最低 level 和已开启的 form。battle 与 buff 只用于战斗域 stats，后者可要求最低 level。规则只派生绝招，不能从绝招再次派生。

示例：`{"marks":[{"id":"badge","group":"school","storyLimit":1}],"derived":[{"id":"badge_art","source":{"kind":"mark","id":"badge"},"skill":"wave"}]}`。另在 special-skills.json 定义 wave；在剧情中[授予标记](game-dsl-v3.md)。Hook 上的 continuation 也要求定义或补丁的所属包必选 rules.foundation，配合 windowKey 或 exclusiveGroup 时还须 rules.windows。

引入 condition_group、unit_count、success_count、filtered_units、onZero 或 checkOnly 的定义包及补丁包须各自必选 `{"id":"rules.foundation","minVersion":"1.1"}`。沿用 1.0 绑定，不强制建立新文件。见[选人、实得和成功判定](battle-conditions.md)。

## 角色成长方案与单件改造（1.0）

提供表或调用相应剧情指令的包在 mod.json 的 capabilities 中必选对应能力，例如 `[{"id":"rules.growth","minVersion":"1.0"},{"id":"equipment.crafting","minVersion":"1.0"}]`。两项可独立使用。以下文件均为 data 下的数组，引用已装配的定义；多个包不能给同一角色绑定两套成长方案，也不能重复定义方案键或配方键。没有绑定的内容沿用原有规则。[剧情调用与回执](game-dsl-v3.md)。

### growth-plans.json · rules.growth

- `id` 是稳定的方案键，`actor` 引用人物定义。每条 `steps` 对应一次升级，第一条从 1 升 2，最多 1000 条。正整数 `cost` 逐级累加；`strict` 默认 false，true 时要求累计经验严格超过累计费用。如 20、30 两步分别在 21 和 51 达标。高等级起始角色跳过已过等级的发放。
- 每步 `points` 发自由点（默认 2），`stats` 加基础属性，`credits` 按分类键发点。属性均为正整数，不含 Wuxue。可配 `gate` 阻止自动升级：最低周目 `round` 从 1 起、`silver` 和一项普通材料 `item/quantity`；达到经验仍须剧情确认突破。
- `capacities` 的 `external/internal` 是外功和内功上限。先选符合周目的指定 `template`，再回退到通用行，同类取已达到的最高周目。相同模板和周目不能重复。降容默认保留超额技能；`rejectOverflow:true` 可拒绝会造成超额的模板选择。
- `choices` 每个选项有唯一的 `id`、分组 `group` 和显示名 `label`。同一角色实例每组只能确认一次。可用 `minLevel/round` 限制可选项。这里的 `points` 是花费（默认 0）；`credit/spend` 消耗步骤中定义的分类点；`template` 改成长模板，`stats` 加基础值，`gift/quantity` 一次赠送普通物品。连续问答可用不同组并按返回键分流。

### forge-recipes.json · equipment.crafting

联合价、整单报价、分档条件、定向和多轮重抽见 [联合付款和高级改造](payments-and-refining.md)。以下为基础配方。

每条用 `id` 标识配方，`item` 指向装备定义。成功支出为 `silver` 与普通材料 `material/quantity`，`chance` 取 0 到 1（默认 1）。失败支出 `failureSilver/failureQuantity` 各自不超过成功支出，默认均为 0。确认前按成功费用检查余额，结算只扣实际一档。

|mode|参数与行为|
|---|---|
|append|追加额外词条组。用 `stats` 固定一项正加成，或用 `table` 指向现有随机词条表；只有随机追加可以设置多次 `rolls`。每次抽取都考虑保留和刚生成的组。|
|replace|同上二选一，替换整组。按组从 1 编号，`locked:[2]` 保护第二组；没有组时可写首组。复合组不可拆。|
|upgrade|同一装备的 `fromRank` 从 0 连续到最高起始阶（至多 99），每阶一条。用 `stats` 给出目标阶的全部加成；例如 9 再升到 12 只取 12。与额外词条独立。|

追加与替换的 `maxGroups` 默认 3，范围 1–32；`rolls` 默认 1，不得超过组上限。随机池不足以完成整批时放弃整批，不扣费用。已存档的方案、选项、分类和升阶定义应保持稳定，修改旧包前先规划存档兼容。
