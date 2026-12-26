# 外部内容审查 · 分批迁入

审查日：2026-12-26。先查 [上游快照 dcec8ee](https://github.com/jyx-remake/jyxr/tree/dcec8eee44bc4fc778b9f70e07f3ca28e9fddb10)，再查本地首批 `ed52022..12793e6` 的 220 个变更文件。下列行号按各自**迁入前**的快照；首批编号只用于追溯本地资料。此处不复制样本正文。

## 口径与范围

- 上游 `git ls-tree -r dcec8ee` 共 899 项：根目录 8、src 802、tests 67、tools 8、docs 12，共 897 个普通文件；另有 2 个子模块指针。没有检查更早的 435 个提交快照。修改当前版本不会删除上游历史。
- 对照本地 1.1.0.6 的 23 份 XML、10 份 Lua 和 197 份参考 C#。按行筛选含相同连续 5 个及以上汉字的片段，命中 **57 个文件、202 行**，其中连续 8 字及以上 36 行。另查短喊话、插值、成组数据、测试依赖、场景和工程配置。重复字串包含常用语、规则和 ID；行数不是侵权数量，未命中也不代表已获授权。
- 判据：项目本体遵循 [GPLv3](../LICENSE)。对无法确认可再分发的成段文字、成组外部数据和实机存档，替换或外置。保留协议字段名、必要的事件及资源标识、数值分析、原作者署名和许可。第三方库按各自条款处理。

## 上游清理清单

| 编号 | 快照中的位置与证据 | 处理 |
| --- | --- | --- |
| U1 | `src/Game.Core/Model/GameConfig.cs:41–93` 12 组列表与本地配置逐项相同，合计 145 个条目（头像 24、配乐 10、天赋 70、音效 18、装备 23）。见原版 main.lua、rollrole.lua。 | 由主包提供，去掉内容默认值；处理空音效列表。 |
| U2 | `Game.Application/MiniGameService.cs:13–74,123–321` 的训练对白、21 个唯一奖励、10 个臂力候选、6 档轻功候选；`Battle/Factories/ProceduralBattleCharacterFactory.cs:13–17` 的 14 个随机模板。对照 DodgeUI.cs:70,246、WhacAMole.cs:15、RoleSelectMenu.cs:338。 | 表归主包；训练提示重新撰写；测试使用自造候选。保持抽取顺序、阈值、成长和去重规则。 |
| U3 | `Game.Application/Battle/Special/SpecialBattleService.cs:75–111,383–384` 的挑战、奖励和退出对白。对照 SceneSelectUI.cs:147,186。另有 `FlyingSkywardBattleEffect.cs:31` 的喊话（AttackLogic.cs:33）、`EquipmentRefinementService.cs:106` 的短提示。 | 改写显示文字，保留选项顺序、失败后果和结算条件。 |
| U4 | `Game.Godot/UI` 的 GameOverScreen:43、ShopPanel:144、ChestPanel:122、BattlePresenter:133 及其 4 个场景预览；对照 GameOverUI.cs、ShopUI.cs、BattleField.cs:1996。另查训练、技能、人物、地图的预览值。 | 同步改写运行时与场景文字，替换外部角色及招式示例。 |
| U5 | `tests/Game.Tests` 中 AffixFormatterTests:20,98,201、CharacterTests:350、ContentAndReplayTests:745,1119,1154,1166,1296、ItemDescriptionFormatterTests:143、SkillDescriptionFormatterTests:111,115、Battle/BattleEngineTests:2509,3587。对照 resource.xml、internal_skills.xml、special_skills.xml、aoyis.xml、AttackLogic.cs。 | 替换说明、音画键和战斗喊话等样本及对应断言；不删断言。其他独立角色和事件示例一并换名。 |
| U6 | `docs/story-authoring.md:53–56` 的两种冒号示例引用旧喊话（AttackLogic.cs:1565）；另见 game-dsl-v3、mod-data-patching、legacy-mod-migration-guide 中的示例。 | 改用自拟对白及人物，保留命令签名和历史问题的证据位置。 |
| U7 | EquipmentRandomAffixGeneratorTests:30 和 MediaReferenceResolverTests:114 硬读仓库外基础包，涉及 4 组词缀参数和 1 个媒体用例。 | 公开回归用自有输入，真实包另在隔离目录核对。 |
| U8 | `mod_launcher_panel.tscn:148` 将本体描述成禁止商用，与项目 GPLv3 声明不符。 | 说明引擎及外部内容分别授权，保留上游署名。 |

## 可保留的引用

- 52 个场景和 2 个字体资源共 **177 次、111 个不同外部路径**。按 `res://assets/` 下的 art、launcher_art、font、animation 统计，分别为 104、4、2、1 个不同路径。文件均未随该上游快照提交。测试里的虚构路径不计。源码审查不等于二进制许可审查：导出时另核实际包含的资源、字体和共享包。
- 仓库内 3 个 SVG 为几何图形，20 份 SampleData JSON 为独立测试数据或空表。未发现随树提交的原版音频、位图、字体、客户端 DLL 或剧情包。
- `jyx-legacy-data` 与 `jyx-legacy-dll` 仅为 Git 指针和地址，普通克隆及公开测试无需初始化。Godot.NET.Sdk 与 Parlot、Microsoft.NET.Test.Sdk、xunit、xunit.runner.visualstudio、coverlet.collector 为构建或包依赖，不代表已取得其他游戏内容的授权。

## 首批增量

按相同方法只查首批新增行，连续 5 字及以上命中 9 个文件、15 行；其中 8 字及以上的两行在实机存档和商店提示。存档为单行 JSON，一行可含多条文本。增量与上游有重合，不能相加。

| 编号 | 本地 12793e6 的位置 | 处理 |
| --- | --- | --- |
| L1 | `tests/Game.Tests/Fixtures/jyx-original/save-slot-2.json` 含 7 条日志、36 项剧情进度及队伍等数据；`OriginalGameTests.cs:120` 断言含一条原文。对应 storys.xml:38,8274,8965 与 newbie.xml:2,10,35,43。 | 存档、真实路线断言和装配入口留在本地隔离回归，公开工程不复制存档。 |
| L2 | `docs/game-dsl-v3.md:394–395`、`docs/audit-story-world.md:35` 的名单示例及 `docs/audit-runtime.md` 的私有输入说明。 | 替换示例，标出历史回归与公开回归的区别。 |
| L3 | `ShopPanel.cs:162` 重排时仍含原购买提示；上游 ZIP 导入和启动器已有后续修改。 | 在合并后的分支上复核，保留上游多层 ZIP、Android 权限和 XML 并发写入修复。 |

## 首批清理结果

U1–U8、L1–L3 均已按表处理。首批 220 个文件中合入 216 个；未引入 L1 的存档、`OriginalGame.cs`、`OriginalGameTests.cs` 及 `Game.Tests.csproj` 的存档复制改动。另改动 41 个路径，包含本清单、忽略规则和上游遗留样例。当前树未加入旧仓库的提交历史。

| 同一组参考资料，按文件、行去重 | 连续 ≥5 个汉字 | 其中连续 ≥8 个汉字 |
| --- | ---: | ---: |
| 上游 897 个普通文件 | 57 文件 / 202 行 | 15 文件 / 36 行 |
| 合入并清理后 909 个普通文件 | 36 文件 / 83 行 | 2 文件 / 2 行 |

两处较长匹配是同一剧情跳转 ID：[运行时的目标段](../src/Game.Application/Battle/Special/SpecialBattleService.cs#L15)和[检查点测试的段名](../tests/Game.Tests/SessionCheckpointTests.cs#L220)。为与既有包兼容而保留。其余匹配包括项目名、技能名、资源键、界面用语和规则描述。审查针对已识别的内容和当前版本，不为外部素材或上游历史作授权判断。

公开树仅用仓库输入，Game.Tests 1,131 项、Game.Expressions.Tests 42 项通过，宿主编译和 Godot C# UID 配对通过。另在本地隔离副本换回真实包的词缀、媒体用例及 3 项原版回归，Game.Tests 1,134 项通过。两组有重叠。未进行图形界面或导出包验证。

## 内容包迁移

将有权使用的游戏内容放在 `mods/<modId>/`，使用[清单与补丁协议](mod-data-patching.md)。场景文件引用的外部资源按路径放在 `src/Game.Godot/assets/` 下。测试用 SampleData 只覆盖规则与装配，不能作为完整游戏启动。

主包 `data/game-config.json` 需提供 `mainMenuMusic`、`mainMenuBackground`、`initialStorySegmentId`、`selectablePortraitIds` 和 `equipmentRandomAffixCountWeights`，并指定游戏使用的首发队员（默认 ID 为 `主角`）。以前依赖引擎内置列表的包需自行补齐相应字段。以下为增量示例，ID 应换成包里已有的角色和物品：

```json
{
  "randomSoldierTemplateIds": ["guard", "scout"],
  "lightnessTrainer": "引路人",
  "strengthTrainer": "铁匠",
  "uniqueTrainingRewardIds": ["pin"],
  "strengthTrainingItemIds": ["tea", "pin"],
  "lightnessTrainingRewards": [
    {"minSeconds": 5, "maxSeconds": 9, "itemIds": ["tea"], "dialogue": "先歇口气。"},
    {"minSeconds": 10, "maxSeconds": null, "itemIds": ["pin", "tea"], "dialogue": "这一趟走得稳！"}
  ]
}
```

- 随机小兵需配置角色模板；臂力训练需要可选物品。轻功奖励按秒数闭区间排列，不能交叠，末档上限可为 `null`。未配置的区间只累计练习。唯一奖励由两种训练共享领取记录。
- `randomBattleMusics`、`enemyRandomTalentIds` 及其三组高难度列表、珍珑装备池按玩法提供。珍珑敌方装备需要武器、防具和饰品三个池。具体键名见 [GameConfig](../src/Game.Core/Model/GameConfig.cs)，JSON 首字母小写。
- 奥义女声、男声、效果音列表可分别省略。显式设置时仍须包含有效的非空条目。缺省列表不播放该声部。

## 第二批迁入

2026-12-26。先复核首批 `b2eab6c` 的保留项，再审查本地 `12793e6..9e30c6d` 的增量。沿用前述 230 份参考输入。首批中较长的标识、技能分类与时辰列表用于规则和接口；未发现需继续隔离的正文、成组内容或素材。

| 检查对象 | 结果与处理 |
| --- | --- |
| 原增量 | 171 个文件均为修改：165 份 C#、5 份 Markdown、1 个项目文件。新增 779 行、删除 747 行。新增行中连续相同的 5 个及以上汉字命中 0 行；含中文的行另查了技术说明、已有提示和音效键。 |
| 原版专用测试 | `OriginalGameTests.cs:159` 只将 `Present` 改为静态方法，依旧仅在本地隔离回归中使用。没有将旧测试文件或实机档放进公开树。 |
| 公开工程 | 迁入其余 170 个文件的相应改动。保留外置训练配置、空音效处理和自造样例。枚举的 C# 名称变化与 JSON 字段值的兼容关系见[推荐规则复核](audit-runtime.md#推荐规则复核)。 |
| Windows 运行时 | 仅在 `ExportRelease` 且 `win-x64` 时指定 `RuntimeFrameworkVersion=10.0.16`。未加入运行时文件、外部媒体或内容包，也未变更子模块指针。 |

合入后，逐文件复查的匹配词和出现次数与首批一致：连续 5 字以上 36 个文件、83 行；连续 8 字以上仍是同一跳转 ID 的两处。以上结论限定于当前公开文件和已对照的来源。

公开树 Game.Tests 1,134 项、表达式 42 项通过；本地隔离树 Game.Tests 1,137 项通过，含 3 项原版回归。宿主常规构建和 UID 检查通过。解决方案启用推荐规则后仅有测试方法命名建议 CA1707 共 655 条。已核对 Windows 发布配置，未重新导出或启动游戏。

## 第三批迁入

2026-12-26。将本地 `9e30c6d..4b43e5f` 中的 Godot 4.8 stable 改动迁入 `79b785c`，保留 .NET 10 和 Windows x64 发布运行时 10.0.16。

| 审查时点 | 范围与结论 |
| --- | --- |
| 迁入前 | 18 份现有文本文件，新增 67 行、删除 39 行。9 行中文均为工程说明；新增行与前述 230 份参考输入连续 5 字以上匹配 0 行。两个复选框的 `.svg.import` 各新增 3 项导入设置，未引入图像。新增外链仅指向 Godot 官方发行页。 |
| 迁入后、提交前 | 复核 18 份迁入文件和本清单。地图场景只改两项字号属性，保留自拟预览文字；README 保留署名、许可和自备资源说明。模板路径为空，未加入编辑器、模板、私有配置、存档或内容包。三份 SVG、许可文件、子模块和 177 处外部资源引用均未改变。 |

完整公开树的连续匹配与第二批相同：5 字以上 36 文件 83 行，8 字以上仍为同一跳转 ID 的两处。未发现本批新增需要隔离的内容。

隔离构建使用 `Godot.NET.Sdk/4.8.0`，宿主编译和 UID 配对通过。已核对发布配置、工具版本及导出脚本语法。非宿主测试输入未变，沿用第二批报告；本批未启动游戏或制作发行包。

## 第四批迁入

2026-12-26。将本地 `4b43e5f..bc2fd93` 的 .NET 11 升级迁入 `8382bde`。Godot 保持 4.8 stable。SDK 以 `11.0.101` 为起点，允许同一功能带的补丁；目标框架为 `net11.0`，Windows x64 发布运行时固定为 `11.0.1`。

| 审查时点 | 范围与结论 |
| --- | --- |
| 迁入前 | 9 份现有文本文件，新增 15 行、删除 13 行。8 行中文均为技术说明，新增行与前述 230 份参考输入连续 5 字以上匹配 0 行。未新增外链、模板、运行时文件或游戏内容。 |
| 迁入后、提交前 | 核对迁入的 9 个文件及本清单，保留 README 中的许可、署名和自备资源说明。仅修改工具链配置、导出脚本与文档。没有带入本地发布目录、存档或原版用例。 |

公开树的 909 个普通文件与上一批逐文件比对，匹配词和出现行数未变；177 处资源引用、三份 SVG、两个子模块指针和许可文件均未改变。本批未发现需另行隔离的内容。

在 .NET 11 下重新运行公开 Game.Tests 1,134 项、表达式 42 项和本地 Game.Tests 1,137 项，全部通过。宿主常规构建和 UID 配对通过。在隔离目录用 `dotnet publish` 核对了 Windows x64 运行时包及框架版本。与迁入前同命令对照，33 条裁剪警告相同。未导出 Godot 游戏包。

## 第五批迁入 · 阶段四

2026-12-26。沿用上游的多层 ZIP 导入、存储权限和转换并发修复，迁入模组接口、双语显示、主题、独立启动器及配套工具。引擎依旧按 GPLv3 提供。[启动器声明与素材来源](launcher-licenses.md) · [无内容构建](exporting.md#独立构建-windows-runtime)

| 时点 | 依据与处理 |
| --- | --- |
| 迁入前 | 以旧分支父提交为基线，审查 908 个路径，新增行与前述 230 份输入的连续 5 字匹配为 27 文件 89 行，其中 8 字以上 7 文件 22 行。清理范围按实际文案和数据归并，不能把匹配行数当作授权数量。 |
| 迁入后、提交前 | 对简繁成对的 54 个键，沿用独立措辞 48 个，移除 6 个内置评语键；训练奖励表和评语改读主包。同步调整战斗回退值、断言以及开局问题和选项的文档示例。未带入旧分支的存档、原版包加载器和真实剧情夹具。 |
| 资源 | 新增 4 份 OFL 字体原件、6 张启动器图和 7 张主题示例图。字库各保留 NOTICE 与 OFL，插图附绘图源，见[主题美术](theme-art.md)。旧字体路径仅供本地兼容，旧素材不在独立引擎内。 |

主包的 `lightnessTrainingRewards[].dialogue` 可沿用普通文本，也能使用[数据语言键](language-packs.md)。独立引擎构建不读取游戏目录。配套原版主题示例和[预览工具](ui-preview.md)需要作者自备兼容主包及其资源，不能据此取得主游戏的许可。公开测试使用独立样本和仓库文件。

公开 Game.Tests 3,802 项、表达式 42 项；本地隔离 Game.Tests 3,805 项（含 3 个原版样本），均通过。宿主编译、脚本 UID、独立 Windows 导出和空目录无窗口启动通过。导出物内的 51 个游戏场景保留 171 处外部引用，涉及 105 个不同路径；启动器场景无需这些素材。此处不代表外部游戏内容或单独发布的二进制版本已经过发行审查。
