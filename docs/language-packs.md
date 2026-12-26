# 语言包 · text.languages 1.0／1.1 与 text.translation 1.0

下文使用可编辑的明文形式。另可将包内整个 `language/` 制成单个 `language/book.jyl`，由作者决定是否加密。清单、语义、回退和顺序规则共用同一加载器。见[发布、独立翻译模板、导入与故障处理](language-distribution.md)。

从现有内容生成分册、自动改写副本、还原原件、维护旧译及核对译文，见[离线本地化工具](localization-tools.md)和[原版简繁实作](original-bilingual.md)。

包名和简介可在 mod.json 明文 name、description 旁分别指定 nameKey、descriptionKey，要求必选 text.languages，键须符合分册语法，默认语言必须与对应明文完全相同。启动器在选定组合前只读提供者自身的语言包，按启动器语言、父级、原值寻找，用原名和译名搜索；未授权、坏包及缺译仍能识别。进入游戏时独立校验，坏绑定阻止装配。清单显示键不更改包 ID、依赖、作者、版本或存档。

在[内容包](mod-data-patching.md)的 `mod.json` 中加入必选能力 `"capabilities": [{"id":"text.languages","minVersion":"1.0"}]`。清单与语言文件放在包根的 `language/` 下，与 `data/` 平级。下面是 ID 为 `river` 的包。只提供展示数据的 addon 可以用 `saveImpact: "none"`，主游戏仍为 `structural`。不声明或仅可选声明时，本版不会读取该目录。

## 最小例子

`language/manifest.json`（严格 JSON，五项必填，大小写敏感，不接受注释、额外属性或重复属性）：

```json
{
  "format": 1,
  "target": "river",
  "version": "1.0",
  "defaultLanguage": "zh-Hans",
  "files": [
    "simplified_chinese/stories/opening.yml",
    "traditional_chinese/stories/opening.yml",
    "english/stories/opening.yml"
  ]
}
```

`language/simplified_chinese/stories/opening.yml`：

```text
# 引号内的空格和 # 会保留。每条文案占一个物理行。
opening.question: "船家问：\"你要去哪儿？\"\n天快黑了。"
opening.home: "回家"
```

`language/traditional_chinese/stories/opening.yml`：

```text
opening.question: "船家問：\"你要去哪兒？\"\n天快黑了。"
opening.home: "回家"
```

`language/english/stories/opening.yml` 可以先只写一条：

```text
opening.home: "Go home"
```

改字时只改引号里的内容，保存 UTF-8 后重新加载。新增分册要在 `files` 里登记。默认语言定义本包完整键集合，其他语言可缺译；缺译直接省略该行。相同句子出现在不同位置时可用不同键。键与身份、命令、资源路径分开，切勿把物品 ID 等程序引用翻译掉。

## 精确约定

- 对于本包语言，`target` 必须是本包 ID；`version` 记录本语言数据的版本，1～64 个 UTF-16 单元，不含空白和控制字符。运行时只查显式绑定，不按原文匹配，不改写旧剧情。
- 每个路径的首段指定语言。语言为 2～3 个 ASCII 字母，可再带 4 字母文字体系和 2 字母或 3 数字地区，分隔符 `-` 或 `_`，忽略输入大小写。`simple_chinese`、`simplified_chinese`、`zh_Hans` → `zh-Hans`；`traditional_chinese` → `zh-Hant`；`english` → `en`；`japanese` → `ja`。保留地区，例如 `zh-Hant-TW` 与 `zh-Hant` 分开；不以地区猜简繁。
- 文件均为 UTF-8，可带 BOM，物理换行 LF 或 CRLF。`.yml` 只支持这里的一行一对，禁止任意 YAML 语法。空行、整行 `#` 注释可用，外侧可用空格或制表符缩进；键后紧跟冒号。键 1～128 字符，以小写 ASCII 字母开头，其余为小写 ASCII 字母、数字、下划线和分段用的点，不可空段。
- 值按 JSON 双引号字符串解码。`\"` 表示引号，`\\` 表示反斜线，`\n`、`\r\n`、`\t` 保留原义。支持冒号、中文标点、Unicode 转义。禁止行尾注释、空值、纯空白和其他控制字符。解码后每值最多 16,384 个 UTF-16 单元。
- 参数 `{name}`、`{0}`、`{@0}` 和 `$MALE$` 等可换序，不可增删或改名。方括号标签、`@loc(...)`、`@text(...)` 引用需要保留拼写和相对顺序。加载只核对现有标记，不执行正文；完整的语法、显示授权和插值检查属于后续高级文本接入。
- `files` 仅列 1～1,024 个相对路径，大小写不同也不能重复。用 `/` 分隔 2～8 段，段内仅 ASCII 字母、数字、下划线和短横线，扩展名固定小写 `.yml`，不含扩展名每段 1～64 字符，整个路径最多 200 字符。保留设备名、越界路径和语言目录内的链接均被拒绝。清单最多 256 KiB，单册 4 MiB，合计含清单 32 MiB、250,000 条。
- 引擎以路径的序号顺序读取，按规范语言与键判重。重复键报告两处来源；其他错误按包、文件、字段或行号定位。修复清单或正文后重新加载。只有整个候选成功才交给调用方。

[加载器](../src/Game.Content/Loading/LanguagePackLoader.cs) 和 [只读语言数据](../src/Game.Content/Loading/LanguagePack.cs)记录提供者、目标、版本、默认语言、路径、行及默认值 UTF-8 的 SHA-256。`Exact` 精确查询单包，缺译或过期时返回空结果。查生效译文用装配后的 [Languages.Resolve](../src/Game.Core/Definitions/LanguageCatalog.cs)。

## 独立译包

目标可以是主游戏、官方扩展或社区内容包，必须自带必选 `text.languages` 和默认分册。一个译包只翻译一个目标；想同时翻译主游戏和 DLC 时做两个 addon。译包只含 `mod.json`、`language/manifest.json`、`language/sources.json` 和清单所列正文。无需复制目标包或创建 `data/`。其他包不能依赖独立译包，剧情的 `has_capability` 不向玩法暴露 `text.translation`。存档比较忽略纯译包的启停、版本和排序差异。

例如给上面的 `river` 写一份英式英文补充包。假设该游戏的 **mod.json 版本**为 `2.1`。译包的 `mod.json`：

```json
{
  "id": "river-gb", "name": "渡口英译", "version": "1.0",
  "type": "addon", "saveImpact": "none",
  "dependencies": ["river"], "dependencyVersions": {"river":"2.1"},
  "capabilities": [{"id":"text.translation","minVersion":"1.0"}]
}
```

译包的 `language/manifest.json`。`version` 是**译包自身**的 mod.json 版本，`defaultLanguage` 与目标一致；译包无需带默认语言正文。

```json
{"format":1,"target":"river","version":"1.0","defaultLanguage":"zh-Hans","files":["en-GB/opening.yml"]}
```

`language/en-GB/opening.yml` 中只写希望覆盖的行。例如 `opening.home: "Head home"`。另建 `language/sources.json`，每个已译键对应翻译时目标默认文案的 SHA-256。这里计算的是双引号内解码后的「回家」，不含文件头、键名、引号和行尾。一个键在多种语言中共用一份指纹，应一起核对。指纹文件也计入 32 MiB 总量。

```json
{"opening.home":"9a6ce4cf2cab6307ec871bb31d10308969fed3dfed4d7da55d07becbb9750796"}
```

**更新时先校对，再换指纹。** 同版源文变化只使对应外译失效。引擎不会自动刷新指纹；本包自带语言分册由原作者一起维护。若目标 mod.json 版本变更，需人工核对后更新 `dependencyVersions`。缺目标、错版本、跨目标写入、未知键、缺失或重复指纹、有效译文改动保护标记、夹带表或未登记文件会拒绝本次候选装配。

## 哪句生效

1. 先取实际生效的目标与键。剧情段整段替换、字段被补丁或祖先路径覆盖后，旧绑定失效；新内容必须自行绑定。不同目标同名键互不借用。未声明或停用的包不提供候选。
2. 每级按合法加载顺序从后往前找有效的独立译包，然后查目标自己的外置分册和该级内联 `locales`。例如 `en-GB` 内联也优先于 `en` 外译。同一语言缺了一个键，只继续找这个键。
3. 从右侧逐段去掉地区、文字体系，例 `zh-Hant-TW → zh-Hant → zh`。不接受 `fallbacks` 自定义跳转。仍无结果就依次尝试尚未检查的本包默认文案和当前原始显示值，最后交回控件兜底。不可显示的候选整条跳过。未识别的宿主语言直接试默认文案，文件语言仍严格校验。
4. 查询结果给出目标、键、最终值、命中项和逐步记录。外置命中含提供包、语言数据版本、加载序号（从 1 开始）、语言、文件与行。`ContentLoadReport` 按译包记录同级外译冲突和过期，超过 50 条汇总；每条仍可从该包 `Entries` 查出。每次重新装配创建新目录快照，失败不会替换旧内容。

## 字形与排版

同一语言的译文有效，不代表目标机器具备所有字形。原版保留原有简繁语言选字和系统补字链，追加随包基础字库；原创主游戏与普通扩展可用 [ui.fonts](fonts.md) 声明按用途、语言、界面选取的 TTF／OTF 及有序补字。字体声明与语言包分开。

可查询字体的阅读模板和规则说明沿用各自的候选回退，找不到时使用作者备用文案等既有退路。主标题、战斗短句等没有其他候选的纯文本显示位置遇到不可绘字形时可用问号占位。缺字诊断按字体实例和码位限量去重，不写入原文、词条目标和存档。系统补字不校对同形字的地区字形或术语正确性。作者应在目标机复核人名、组合字符、标点、图标和滚动后的入口，见[阅读偏好](reading-preferences.md)。

## 启动器与游戏语言的来源

客户端分别内嵌启动器（[简中](../src/Game.Content/Language/zh-Hans/launcher.yml)、[繁中](../src/Game.Content/Language/zh-Hant/launcher.yml)、[英文](../src/Game.Content/Language/en/launcher.yml)）和系统界面（[简中](../src/Game.Content/Language/zh-Hans/system.yml)、[繁中](../src/Game.Content/Language/zh-Hant/system.yml)、[英文](../src/Game.Content/Language/en/system.yml)）两册。每册的三种语言须有相同键集、受保护参数和标记。修改这些内嵌文件需要重新编译。普通内容包和独立译包只能给自己的目标提供译文，不能借同名键覆盖导入提示、存档风险或确认按钮。

- [启动器](launcher-and-title.md)取全局选择。主游戏启动或成功应用组合后，标题、设置、存读档、分页及点查等系统控件使用下文的主游戏目标语言。客户端只查已内嵌的语言，允许逐级去掉地区等后缀（如 `zh-Hant-TW → zh-Hant`）；未选择或不支持时用简中。不会从地区推断简繁。
- 作者内容仍按本包键和译包顺序查找；例如支持日语的主游戏选日语、全局繁中时，日文内容、简中系统菜单和繁中启动器可以同时出现。
- 内嵌短句的 `{@0}`、`{@1}` 等按位置只替换一次。玩家名、备注、包 ID 和实际按键名都按字面插入。操作仍绑定原 ID，译成同名不会合并按钮。

`launcher/settings.json` v3 的可选字段示例：

```json
{"Version":3,"PrimaryModId":"beta","EnabledAddonIds":["jp"],"GameOrders":{"alpha":["two","one"],"beta":["jp"]},"Languages":{"Global":"zh-Hant","Games":{"beta":"ja-JP"}}}
```

`Global` 只接受内置语言，`Games` 按主游戏 ID 存规范化标签；不写某游戏表示继承。某项语言值无效时忽略该项，语言块结构错误时忽略该块。无偏好时不写 `Languages`。应用时原子更新启动器设置，语言不进入游戏设置 v9、个人存档或档案。预览不改进程语言或已发布的会话。

### 跟随与运行中切换

1. 先取玩家对当前主游戏的独立偏好；无独立项则直接跟随启动器。主游戏的默认语言只用于无偏好或目标不可用时。恢复跟随会删除当前游戏的独立项。回退不写回偏好。
2. 主游戏自己的默认分册、有效外置条目、内联语言和已启用且目标为它的有效译包决定可用范围。过期译文、其他游戏、扩展包自身和客户端的语言不算。请求可沿父标签匹配；匹配后保留所请求的地区，缺译按键补。整个语种不可用时标题、系统和内容统一改以主游戏默认语言为目标；没有默认分册则回简中。没有显式偏好也没有默认分册时，沿用旧内容的宿主语言和简中系统控件。
3. 在游戏内用 **F8** 或设置、长文中的「游戏语言」。只切换已装配的显示数据。修改文件或增减译包后，到启动器重新扫描并应用组合；预检失败仍使用原会话。语言偏好保存失败不发布新显示。
4. 标题、设置、地图和 HUD 更新文字。长文保留原展开段、焦点和阅读锚点。选择题重绘沿用原请求、分支键和限时起点，动态值按原输入保留；只重新翻译已绑定的字面量。卡片和半按取消，旧按钮或确认不能授权消费。已报价的 `flow_exchange` 和 `buy_offer` 在换语后确认返回 `stale`，需另行发起交易。切换不会重跑剧情、抽取见闻或发奖。
5. 当前对白和称谓保留至本句结束，下一句按新语言渲染。其他不能安全重排的页面重新打开时生效；战斗、视频和过场字幕结束后再切换。回看保存显示时的已读前缀、允许公开的提示和当时收据；不补未读内容，不按新状态重算。读档或切换主游戏清空会话回看，保留存档里的自填名及自由文本。

[语言预览](../src/Game.Content/Loading/LanguageAvailability.cs)只检查当前解析出的组合。按目标包的默认语言键去重，同一键优先计入直接匹配，其次计入父语言，其他算缺译。已过期外译不计入有效候选；默认兜底和内联候选不冒充外置翻译。窗口列出已声明的内联语言供选择。预览不装配剧情和世界，不验证最终显示槽归属、字体或每处文本能否显示，实际使用以上述逐键解析为准。

### 字幕和配音

游戏中按 **F8**。提供多种语言时可以固定「对白字幕」；有绑定配音时还可选「跟随游戏文字」「原声」「关闭配音」或存在可用配音的语言。默认两项都跟随主游戏实际采用的文字语言。选原声跳过译音，选译音按句回退；关闭配音保留音效，关闭音效总开关也会关闭配音。已有选择暂时缺包时保留偏好，可重新选择跟随。运行中恢复跟随同时重置这三项，启动器修改界面语言保留各游戏的独立字幕与配音选择。

字幕只影响剧情对白正文、称谓及对应高级文本。选项题干、交易、地图、系统提示仍按游戏文字显示。直写原文不会自动翻译；本功能不为影片生成或拆出字幕和声轨。换语从下一句生效，当前句与回看保留已呈现的内容。偏好在启动器设置的 `Languages.Dialogue` 下按主游戏 ID 存放；缺项表示跟随。示例：`"Dialogue":{"river":{"Subtitles":"zh-Hant","Voice":"original"}}`。详见[译图与音轨](media-index.md)和[逐句配音](sound-bindings.md#逐句配音)。

## 给剧情加语言键

在含剧情的包里将 `text.languages` 设为**必选 1.1**。清单和明文分册沿用上述格式，1.0 仍按字面显示剧情里的 `@loc(...)`。以下段落只需这项能力：

```text
# 渡口
：[#style=bold]@loc(ferry.question)
- @loc(ferry.cross)
  change_silver(3)
- @loc(ferry.work)
  change_silver(5)
```

在清单列出的默认语言分册中写：

```text
ferry.question: "渡船正要离岸，你打算做什么？"
ferry.cross: "撑篙送客，赚三两银子"
ferry.work: "留下卸货，赚五两银子"
```

译文分册沿用相同键。未提供目标语言译文时按目录回退。可混用直写正文、`@loc(键)`、`@loc(直接依赖包ID:键)` 和原有的完整对白 `@text(包ID:模板)`。键属于最终生效段的作者包；跨包调用、跳转、返回与整段替换均按实际段来源重新选择。跨包引用需要来源包提供此键的默认文本；非直接依赖、坏引用和缺默认键在装配时报错。不要把译包的 ID 写成目标 ID。

| 显示位 | 写法与边界 |
|---|---|
| 对白或题干 | `主角：@loc(greet)`，旁白省略主角。引用占完整正文；`[#style=bold]` 留在题干上，选项的 `if` 留在引用后。译文中的 if 不参与分支解析。 |
| 说话人称谓 | `主角@loc(alias)：@loc(greet)` 只改显示称呼。原身份继续决定头像和语音。仅有称谓没有人物时可写 `@loc(alias)：@loc(greet)`。 |
| 变量 | 分册如 `greet: "你好，$MALE$！"`。可重新排列旧变量，不能增删或改名。先解析作者引用，再插值一次；玩家输入、运行时变量都不能生成新的引用。 |
| 命令 | 在原引号内写完整引用，如 `suggest('@loc(hint)')`、`intertitle('@loc(scene)', 'upper')`、`journal('@loc(note)')`（别名 log）。日记保留写入时文字。 |
| 命名 | `input_name('主角','@loc(initial)')`。译文是输入框的初值。直接确认保留默认分册原文；若该原文就是人物定义名则跟随定义显示。主动编辑后保存输入原值。 |
| 动态菜单 | `flow_choose('side','@loc(ask)',['west','east'],['@loc(left)','@loc(right)'],15000)`。题干和标签列表中的直接字符串字面量可翻，返回键、结果变量和超时不变。原有 `@option` 与按钮、预览机制照常工作。 |
| 交易确认 | `flow_exchange('craft',1,'',1,'deal','once',0,'@loc(ask)','@loc(ok)','@loc(no)')`；`buy_offer('market','ticket','paid','@loc(ask)','@loc(ok)','@loc(no)')`。末尾三个新增显示参数均可省略或留空，依次是报价之后的附加说明、确认和取消按钮。真实报价固定保留。 |

原命令所需能力仍须单独声明，例如动态菜单需要 story.flow，兑换还需 data.tables，联合付款需要 economy.payments。不要把语言键放入事件身份、人物或物品 ID、表达式、赋值、动作、资源路径或菜单返回键。表达式产生的普通字符串不会作为语言引用解释。需要结构化条件、图标或效果时用[高级文本](reading-text.md)。

## 给游戏数据加语言键

开启本包的 `text.languages` 后，可以只替换某个显示值，其他字段照旧。例如在已有物品定义中保留 `"id": "river-tea"`，把 `name` 的字符串换为：

```json
{"name":{"$loc":"data.items.name_0002","source":"松风茶"}}
```

这是字段片段。将以下两项分别写在清单列出的简中、繁中分册里：

```text
data.items.name_0002: "松风茶"
```

```text
data.items.name_0002: "松風茶"
```

`$loc` 是写入该字段的内容包自己的键，`source` 必须与该包默认分册精确相同。对象只接受这两项。加载时保留逻辑原文，显示时按当前语言、地区回退和译包优先级取值。未转换字段仍是普通字符串，数据文案不会作为剧情或表达式执行。动作、条件、资源路径、价格和所有引用仍按原 ID 编写；同名对象可以独立翻译。任务提醒的标题、详情仍引用阅读文本，词句用其 `languageKey`，不要给任务 ID 加包装。

| 位置 | 可绑定的显示值 |
|---|---|
| 主包游戏配置 | `lightnessTrainingRewards[].dialogue` 支持普通文字或 `$loc`。按最终生效的档位显示，训练奖励 ID 和秒数不翻译。 |
| 人物、成长模板、商店、物品标签、战斗、随机出场槽、奥义、塔层 | `name` |
| 物品与装备、内外功、特技、招式、状态、天赋、地图、塔 | `name`、`description`；装备模型词条、地点事件可写 `description` |
| 门派 | `name`、`description`、`primaryFocus` 及 `signatureSkillNames`、`masterNames`、`traitTags` 中的各个显示值 |
| 地点、称号、说明性资源 | 地点 `name`、`description`；无名地点可在 ID 旁加 `displayName`，原文须为该 ID。称号资源 `nick.侠客` 可加同样的标签，原文为 `侠客`。仅 人物、nick、ItemTrigger 组的 `value` 可翻译。 |
| 提示、战斗文本 | 提示 `text`、特技 `speech.lines` 及[白名单](../src/Game.Content/Loading/DataTextLoader.cs)中的原版效果参数按定义、字段和抽中行显示。喊话、飘字和跳过原因在呈现时取词，恢复量单独保留；不按同句反查，不重抽。 |

补丁的 `test` 用逻辑原文，定位仍写原始 ID；`set`、`merge` 和插入操作的写入值可用本包的键。用普通字符串覆写会撤销该字段此前的绑定，即便两段文字相同；未改字段保留各自来源。只为既有内容提供译文时用独立译包，不要用数据补丁。地点显式名优先，无名时先查同 ID 的人物，再退到派生标签或原 ID。人物沿用定义名时跟随语言；玩家输入与运行时改名按原样保留，包括与默认名相同的输入。来源不明的旧存档保留存入的名字。

## 游戏内界面和收据

角色、武学、物品、战场等名称和说明由内容包按上表提供。按钮、单位、公开的限制原因、预计与实得标签等由客户端提供，见 [游戏内短句分册](../src/Game.Core/Language/zh-Hans/)（common、party、craft、narrative、battle）与[繁中对应分册](../src/Game.Core/Language/zh-Hant/)。这些键与启动器、系统控件及 MOD 的键相互独立。游戏内短句按会话显示语言取值，`zh-Hant` 及子标签取繁中，其余暂回简中。已有启动器、标题和系统控件的英文仍可使用。内容包的译文继续按自己的装配顺序和逐键回退规则解析。

引擎分册使用和明文语言包相同的单行键值写法；`{@0}`、`{@1}` 等位置参数只替换一次，实参里的同名文本按字面显示。这是引擎内部格式；作者模板继续用下节的具名变量。引擎装入两个语种时核对键集、占位和标记；译包不能覆盖内置交易或领奖凭据。繁中分册为 OpenCC 初稿，待校。

界面只能格式化业务已经公开的内容：不因缺译展开隐藏费用、检定概率或未读分支；时间、物价、伤害、掉落和归属继续取自原时钟、报价、事件与收据。重新查看结构化战果可用当前语言展示同一张收据；已记入对白回看的当时文字和玩家输入保持原样。显示名不能作为对象 ID、操作指令或发奖依据。已打开界面按[运行中切换](#跟随与运行中切换)处理。

## 绑定现有规则说明

在已必选 `text.templates` 和 `text.languages` 的内容包中，给 [data/text-templates.json](rule-text.md) 的某一项加 `languageKey`，例如：

```json
[
  {"slot":"external","id":"wave","text":"{name} 消耗 {cost}","languageKey":"skill.wave.cost",
   "locales":{"en":"{name}: {cost} MP"}}
]
```

本包默认分册写 `skill.wave.cost: "{name} 消耗 {cost}"`；英译可写 `skill.wave.cost: "{cost} MP for {name}"`。缺默认键拒绝装配。若说明原值已改而默认分册未跟上，跳过外置文案。普通规则模板还能使用受控数量和称谓语法，例如 `"{quantity:plural|one=One item|other=# items}"`；分类要有 `other`。称谓选择如 `"{gender:select|male=He|female=She|neutral=They|other=They}"` 只可用已有 gender 信息替代一个源 `{owner}` 占位，因为 `{name}` 也可能指技能或天赋。其余变量身份、条件及结构必须与源文相符，不能借译文增加读取或泄露未公开分支。阅读模板也可以在声明 `text.languages` 后用 `translate`、稳定 `languageKey` 和具名只读 `values`；译文可重排这些值，不能添加新读取、样式、条件、图标、词条目标或动作。渲染后仍按原槽长度和字形检查，变量按字面文本插入，不会再次解析。没有 `languageKey` 的旧模板与包继续兼容。
