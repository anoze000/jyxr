# 阶段三审计：剧情、世界、角色与物品

依据：上游 `ed52022` 的 [TODO](../TODO.md) 顺序，本地 1.1.0.6 转换数据与参考代码。本文记录本地 `12793e6` 的静态证据和执行决策；回归及导出见[当时的本地验证记录](audit-runtime.md#验证入口和限制)。未操作玩家存档，未逐分支通关。

## 发现并修复的状态问题

| 风险 | 证据与处理 | 回归入口 |
| --- | --- | --- |
| 交易半途失败或旧条目操作同名物品 | 旧 `Sell` 先移除再计算金额，`Buy` 先扣款再算奖励，堆叠加法可回绕。现在先校验来源引用、总价、余额、奖励容量与购买计数；储物箱统一转移入口，先检查目标容量。堆叠加法检查溢出。 | [ShopServiceTests](../tests/Game.Tests/ShopServiceTests.cs) |
| 一次性地点被重放 | [MapService](../src/Game.Application/MapService.cs) 的旧点位可重复取得执行对象，已提交的对象也可再派发。现在出发前核对地图和完成键，提交前核对状态且只能认领一次。不会重复求值随机条件。大坐标平方及长时间推进、到期比较先扩大数值范围，异常日期在恢复时拒绝。 | [MapServiceTests](../tests/Game.Tests/MapServiceTests.cs)、[SessionCheckpointTests](../tests/Game.Tests/SessionCheckpointTests.cs) |
| 旧小游戏把奖励发给新进度 | 原先宿主忽略取消并返回后直接使用当前 session。轻功、点穴在小游戏返回和各段对话结束时核对发起状态、流程和取消标记；轻功抽奖改用会话随机源。原版仅调用 `qinggong`、`dianxue`、`levelup`，三者已有实现。 | [MiniGameServiceTests](../tests/Game.Tests/MiniGameServiceTests.cs) |
| 剧本递归或连续跳转阻断流程 | [StoryRuntimeSession](../src/Game.Core/Story/StoryRuntimeSession.cs) 原来可无界递归 `call` 或循环 `jump`。限制同时嵌套的步骤块为 32，连续自动步骤为 8,192；对白、选择、战斗重置连续计数。超限产生剧情异常，交由执行范围恢复检查点。原版转换剧本没有 `call`。此限制针对单次运行内的 DSL，不是外部宿主递归调用的通用限流。 | [StoryRuntimeTests](../tests/Game.Tests/StoryRuntimeTests.cs) |
| 调试命令混入地图与世界事件 | 原共用含调试命令的 dispatcher。现在 [StoryService](../src/Game.Application/StoryService.cs) 仅为控制台显式注册调试命令，普通剧情与地图、世界触发共享内容注册表；有专属上下文的调用获得独立变量边界。 | [DSL 参考](game-dsl-v3.md#调试控制台) |

## 上游项目逐项处置

“保留”表示当前原版采用该规则；“按需”是有前置条件的扩展提案，未添加对应玩法。对已有实现以当前代码而非旧待办描述为准。

| 序号 | 结论与依据 |
| --- | --- |
| 1 | **评估完成。** 一次性选项可用选项条件和显式 flag，写入当前存档；执行上下文为只读、调用结束即释放，已有动态变量会持久化。段名就是入口，完成集合与最后一段用于查询。详见下方六项语义。 |
| 2 | **保留实例。** `PartyService.Join/Follow` 对同 ID 只移动，不替换角色；首次跟随补发失落的队伍变更通知。同一人物的两种成长模板都映射为同一实例 ID，试炼用显式学技能、天赋、精通命令。缺少既有角色重建时经验、装备、命名与存档继承规则，不把换模板塞进入队命令。 |
| 4 | **按需。** 初始装备由 `EquipmentIds` 和实例工厂建立。当前原版没有初始锻造参数需要存储，实例词条由装备记录保存，不引入重复字段。 |
| 5 | **已有实现并补强。** `StoryCommandLibraries.MaxSkillLevel` 将指定 levels 原样传给 `TryAddSkillMaxLevelBonusOnce`，不存在指令高周目额外加成。`SkillMaxLevelPolicy` 加档案和周目后再钳制，改用 long 防止大额有效奖励相加先溢出。 |
| 6 | **已有实现。** `ItemUseService.ResolveSkillBookMaxLevel` 取书本与当前上限较小值，配置可忽略书本上限。原版残章使用 `SkillMaxLevelRewardDefinition` 即时发精通，没有独立累积进度条需求。 |
| 7 | **已有实现。** 原始 `main.lua` 规定每 2 周目增加技能等级，内外功均上限 20。原版配置一致。`BattleStateFactory.BuildBattleStateCore` 对临时随机单位调用 NPC processor；普通、擂台走 `ApplyNpcRoundPowerUp`，珍珑使用自己的强化。 |
| 8 | **实施。** [CharacterService](../src/Game.Application/CharacterService.cs) 统一判断当前名册实例、已学技能、派生技能与装备内功。详情和洗练书共用主动遗忘资格，剧情强制 `remove` 独立。 |
| 21 | **实施。** `FormatterTextCn.GetWeaponTypeNameCn` 负责属性名，`GetSkillSchoolNameCn` 返回“剑／刀”等技能系名；`AffixFormatter` 统一调用。 |
| 23 | **保留单队。** 同一名册已有队员、跟随、后备三种互斥位置。原版没有多队切换指令，不改变已有存档结构。 |
| 25 | **保留地图点位。** `MapService` 解析默认入口、指定入口与上次位置；`LocationState.ChangeMap` 只记地图 ID，位置另按地图保存。由此结清行内“加参数？”；不添加无原版数据来源的连续地形。 |
| 26 | **实施。** 用 `MapObjectState` 替换地图标记、按钮、提示与应用层重复传递的元组。对象由 `MapLocationDefinition` 定位，当前可交互行为由 `MapEventDefinition` 给出，持久进度使用 `MapEventProgressState` 的三元键。预览和点击复核地点所属状态；同图换档后旧标记失效。现有地点、触发、调查、物品发放和储物箱共用这一套定义，不增加同义 JSON 类型。 |
| 27 | **按需。** 现有剧情命令按 await 顺序提交演出。没有原版多轨时间线或镜头轨输入，不发明并行演出或新存档字段。 |
| 28 | **实施。** 地图事件的 `when`、`repeatMode` 和 `action` 组成遭遇触发条件。`battle(id, winStoryId, loseStoryId)` 将战斗和可选分支组成 `BattleEncounterDefinition`，`BattleResultProjection` 决定继续、调用对应剧情或结束游戏。默认失败不提交一次性标记；指定败北剧情后按分支执行结果提交。宿主复用剧情的战斗入口，替换进度后丢弃旧结果。内联 `BattleStep` 继续支持独立分支。 |
| 29 | **实施。** [StoryTextInterpolator](../src/Game.Application/StoryTextInterpolator.cs) 与条件读同一表达式环境；发言人、对白、提示和选项支持内建值、动态变量、上下文。原版使用的三个大写保留占位符仍按角色名和珍珑进度解释。未知标记原样显示。 |
| 30 | **实施。** [控制台](../src/Game.Application/StoryCommandLineService.cs) 支持 `add_random_item ["青藤散", "桐花露"] 2`、`join_random ['林照溪','许听澜']`；使用实际注册名。列表复用 DSL 字面量，保留引号内空格、逗号、方括号；混合类型、嵌套与非字面量不允许。见 [解析与执行样本](../tests/Game.Tests/StoryCommandLineServiceTests.cs)。 |
| 31 | **实施。** 原版 170 条商品（117 物品、48 精通、5 元宝）按奖励类型读取；旧 `contentId`、残章后缀只在转换时处理。[商店](../src/Game.Application/ShopService.cs)按店和商品 ID 限购，残章余量还受可提升整份数约束。商品可配 `requiredStoryId`（完成该段后才展示及允许购买）、`maxClaims` 配正整数 `refreshDays`（自游戏第 1 日起按固定天数分期；每个商品只保留最近一次购买的周期，旧记录默认为第 0 天，普通商品沿用原存档字段）。店级 `enableBuyback: true` 允许当次按卖出价回购，保留装备实例及词条，关店、再开店或切档失效。默认无刷新、剧情锁和回购。[商店面板](../src/Game.Godot/UI/Shop/ShopPanel.cs)在“全部”内按需提供元宝购买、兑换元宝筛选，默认顺序不变；`ExecuteShopAsync → ShowShopPanelAsync → PanelHost.AwaitClosedAsync` 等待退出场景树后继续，取消会关闭面板。见 [交易与回存样本](../tests/Game.Tests/ShopServiceTests.cs)。 |
| 32 | **实施原版缺口。** 两个功能道具中“刀”已有专属效果，“洗练书”旧为无效果。根据本地 `items.xml` 及参考 `MapUI.cs:2027`，由工作区 `original/tables.py` 转换为唯一效果 `forget_skill`：选特技、外功或未装备内功，不能批量，取消或过期不扣书。剧情物品可显式配置单个 `run_story` 主动使用；原版的 23 种未配置，仍由剧情消费。装备转移不再因 `consumeOnUse` 二次消耗；洗练先确认新实例已入包再减堆叠。见 [ItemUseServiceTests](../tests/Game.Tests/ItemUseServiceTests.cs)。 |
| 34 | **保留现有展示。** 选装备仍复用物品格和详情，资格由 `ItemUseService.AnalyzeTarget` 负责。没有原版新套装、比较面板或替换确认需求，不另建空 Presenter。 |
| 40 | **上游已改。** `GenerateRolls/GenerateSingleRoll` 用 [WeightedRandomSelector](../src/Game.Core/WeightedRandomSelector.cs) 的整数票据累计命中；去重重试最多 1,024 次，不存在待办所述的无限整轮重试。保留阶段一分布，不切回旧投骰序列。 |
| 41 | **保留类型去重。** `GetKey/Matches` 同步区分随机属性、外功、内功、招式、奥义等类型，目标信息仍在词条内。允许同类不同目标同时出现会改变装备强度与掉落分布，原版沿用现有策略。 |

### 第 1 项：DSL 语义边界

| 议题 | 原版方案与存档影响 |
| --- | --- |
| 一次性选项 | 作者以稳定变量名控制显隐，选择分支写 flag；失败按现有检查点恢复。不将排序下标当成持久 ID。 |
| 局部变量 | 当前 `StoryExecutionContext` 供临时只读输入，如 `item_target`，同一剧本内 call 可读；可写局部变量要先规定遮蔽和递归作用域，原版不需要。 |
| 标签与元数据 | 展示样式已有 `[#style=...]`；非运行语义注释不写档。检索标签应由编译工具索引，当前没有运行时消费者。 |
| 入口段 | 调用者指定段 ID，启动由 MOD 配置决定；不新增第二来源或存档字段。 |
| 访问历史 | 完成集合和最后一次成功完成段已入档，未完成调用不视为访问完成。计次和完整访问日志无原版条件引用。 |
| 输入语法 | `input_name` 已由宿主交互，结果落在角色。通用输入尚无原版数据或校验要求；不将 UI 半输入文本持久化。 |

尚待实机核对：洗练选项的层级和滚动、取消与读档时的显示收尾、地图演出及小游戏界面的实际取消回调。普通 .NET 回归只覆盖应用层，不能替代这些操作。
