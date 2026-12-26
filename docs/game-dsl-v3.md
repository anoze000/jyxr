# 游戏内容 DSL v3 参考

本文是剧情、地图事件、世界触发、天关条件和调试控制台的统一参考。内容作者通常只需阅读“快速开始”“条件表达式”“查询参考”和“指令参考”；引擎扩展方式放在文末。

剧情源文件使用 `.story`，游戏加载 MOD 时在内存中自动编译。段头、缩进、对白、控制流、变量与战斗分支的完整说明见 [剧情源码编写指南](story-authoring.md)。本页集中维护命令与表达式参考。模式战斗的 `battle_entry`、配置与选项归属见[战斗模式与场次](battle-modes.md)。 布阵入口的 `- cancel` 分支见[出战资格与取消](battle-deployment.md)。 `- draw`、`- surrender` 与限时结算见 [battle.modes 1.4](battle-objectives.md)。[AI 行动候选](battle-candidates.md)的定义包和剧情调用包须各自必选 battle.modes 1.6。启用[AI 策略](battle-strategy.md)时各自必选 1.7。[连续挑战](battle-series.md)必选 1.8，可在 battle_entry 下传 count、select 和 result。[跨场携带与暂停恢复](battle-carry.md)必选 1.9，通过同一 battle_entry 继续。

[1.11 挑战奖励](battle-rewards.md)在入口配置。查询 `battle_wins('star.six')` 取通过次数，`battle_claims('star.six')` 取已用额度，`battle_granted('star.six','skillCap','松风剑法')` 取本次实际变化。三个查询均只读。

## 快速开始

以下例子使用自拟的角色、地点和道具 ID，实际运行时请替换为内容包中的定义。剧情 command、地图 action 和控制台完整模式都写成函数调用：

```text
change_item('青藤散', 5)
change_silver(-500)
journal('渡口的掌柜托我去找守灯人。')
story('听潮馆_访守灯人')
```

分支、选项、地图事件、世界触发和天关的 `when` 写成返回 Boolean 的表达式：

```text
silver >= 500
in_team('女主') and story_completed('女主入队')
current_time_slot not in ['子', '丑']
not story_completed('听潮馆_守灯成功') and chance(0.1)
```

DSL 字符串优先使用单引号，提高源码与 JSON 中表达式的可读性。

地图与世界触发使用 `action` 和可选 `when`，天关使用可选 `when`。省略 `when` 等价于 `true`。

### 剧情选项条件

必选 [story.options 1.0](story-options.md) 后，普通选择和 flow_choose 共用导航、条件按钮、锁定说明与按键复核。可另选[选项预览与行动](option-preview.md)自动报价、检定，或只给选项增加条件悬浮说明。

剧情对白后的选项支持单项尾缀条件，以及互斥的 `if / elif / else` 分支块：

```text
主角：请选择
- 离开
- 购买 if silver >= 100
if morality >= 50
  - 正道选项
  - 特殊正道选项 if rank <= 5
elif morality < 0
  - 邪道选项
else
  - 中立选项

if has_var('hidden_route')
  - 隐藏路线
```

每个 `if` 开启一条独立条件链，只有紧随的 `elif / else` 与它互斥。普通选项、单项条件和多个条件链可以按源码顺序混用。分支条件与访问到的单项条件各求值一次；未选中的 case 及其中的单项条件不会求值。所有条件过滤后没有可见选项时剧情执行失败。

## 条件表达式

[ui.conditions 1.0 · 通用条件](reading-conditions.md)：剧情、地图事件和世界触发可用 `condition('包名:条件键')` 引用支持 game 的布尔条件。调用包须必选该能力；使用字面量键，跨包须声明直接依赖。

### 值与字面量

仅支持 Boolean、Number、String 和同构 List：

```text
true
false
12
-3.5
6.02e23
'江湖'
['辰', '巳', '午']
```

Number 是 invariant-culture `double`。绑定到 `int` 参数时，数值必须没有小数部分且位于 `Int32` 范围内。不同基础类型之间没有隐式转换。

支持条件表达式 `条件 ? 真值 : 假值`，只对选中的分支求值。不支持 `null`、赋值表达式、成员访问、索引、语句序列或字符串拼接。列表元素异构、除零、非有限结果和异类型比较都会报错。

### 运算符与优先级

从高到低：

1. 括号、列表和函数调用
2. 一元 `not` / `!`、`+`、`-`
3. `*`、`/`、`%`
4. `+`、`-`
5. `<`、`<=`、`>`、`>=`、`in`、`not in`、`!in`
6. `==`、`!=`
7. `and`、`&&`
8. `or`、`||`
9. 条件表达式 `? :`，按右结合解析

`and`/`&&` 与 `or`/`||` 都短路。内容中优先使用单词形式，复杂条件用括号明确意图：

```text
in_team('许听澜') and character_level('许听澜') >= 20
not (difficulty == 'crazy' or round >= 3)
'辰' in ['子', '丑', '辰']
current_time_slot !in ['子', '丑']
```

`value in list` 等价于 `contains(list, value)`；`not in` 和 `!in` 是反向形式。右侧必须是列表，非空列表的元素类型必须与左侧一致。

标识符区分大小写。内建值、函数与指令统一使用小写 snake_case；剧本变量还可以使用中文等无大小写 Unicode 字母。标识符可以字母或下划线开头，后续可以包含数字，例如 `是否拜师`、`门派声望_2`。

## 查询参考

### 内建值

| 名称 | 类型 | 含义 |
| --- | --- | --- |
| `silver` | Number | 当前银两。 |
| `yuanbao` | Number | 全局档案元宝。 |
| `round` | Number | 当前周目。 |
| `difficulty` | String | `normal`、`hard` 或 `crazy`。 |
| `sect` | String | 当前门派 id。 |
| `morality`、daode | Number | 当前道德. |
| `rank` | Number | 当前江湖排名值。 |
| `elapsed_days` | Number | 已经过的世界天数。 |
| `current_map` | String | 当前地图 id。 |
| `current_time_slot` | String | 当前时辰，以十二地支表示：`子`、`丑`、`寅`、`卯`、`辰`、`巳`、`午`、`未`、`申`、`酉`、`戌`、`亥`。 |
| `friend_count` | Number | 正式队员数量，只计算可参战队友（members），不含跟随队友。 |

### 查询函数

| 调用 | 返回 | 说明 |
| --- | --- | --- |
| `item_count(item_id)` | Number | 背包中的物品数量；未知物品 id 记录 Warning 并返回 `0`。 |
| `favorability(character_id='女主')` | Number | 指定关系目标的好感；别名 `haogan`。 |
| `character_level(character_id)` | Number | 活动队伍角色等级。 |
| `character_stat(character_id, stat)` | Number | 活动队伍角色基础属性。 |
| `skill_level(character_id, skill_id)` | Number | 外功或内功等级；角色未学会时为 `0`。 |
| `map_event_completed(map_id, location_id, event_id)` | Boolean | 指定地图地点下的事件是否已完成；事件 ID 只需在所属地点内唯一。 |
| `story_completed(story_id)` | Boolean | 剧情是否完成；别名 `should_finish`。 |
| `last_story_is(story_id)` | Boolean | 最近完成的剧情是否匹配；别名 `follow_story`。 |
| `has_time_key(key)` | Boolean | 是否存在剧情限时 key。 |
| `in_team(character_id)` | Boolean | 是否在活动队伍；别名 `active_party_contains`。 |
| `has_var(name)` | Boolean | 动态剧情变量是否存在。 |
| `has_flag(name)` | Boolean | 不存在时为 `false`；存在但不是 Boolean 时报错。 |
| `contains(list, value)` | Boolean | 严格类型的列表成员判断。 |
| `chance(probability)` | Boolean | 按 `0..1` 概率随机判断。 |

活动队伍包含正式队员（Members）和跟随队友（Followers）。角色等级、属性和技能查询要求目标位于其中之一；主角可以直接查询，查询其他角色时考虑先用短路保护：

```text
skill_level('主角', '回澜拳') >= 10
in_team('许听澜') and character_level('许听澜') >= 20
in_team('许听澜') and skill_level('许听澜', '听潮剑法') >= 5
```

### 读取内容包常量

每个使用常量的剧情包都要必选 [data.constants 1.0](mod-data-patching.md#常量定义与来源追踪)。键缺失时使用查询的第二个参数；键存在时只按声明类型读取，错型报错。以下均为只读操作：

|调用|含义|
|---|---|
|`has_constant(id)`|是否存在该定义，包括显式为空的定义|
|`constant_is_null(id)`|是否存在且值为 null；缺键返回 false|
|`constant_int(id, fallback = 0)`|读取 integer|
|`constant_number(id, fallback = 0)`|读取 number|
|`constant_bool(id, fallback = false)`|读取 boolean|
|`constant_text(id, fallback = '')`|读取 text|

```text
# 山驿_补给
if has_constant('stop.grant') and not constant_is_null('stop.grant')
  change_silver(constant_int('stop.grant'))
```

键存在且为 null 时，用 `constant_is_null` 分支处理；直接取值会报错。实际的零、假和空串都是有效值。装配时检查生效剧情的直接字面量键和缺省参数，动态参数在运行时检查。普通调用会先计算所有参数，避免把随机抽样放进缺省参数；如需按条件抽样，用条件分支。

### 动态叙述与见闻

[动态叙述与事件候选池](encounters.md)：ui.rich-text 1.1 的 variants 按条件与优先级展示。story.encounters 1.0 的 `encounter_pick(池,触发编号,结果名)` 固定本次结果，`encounter_claim(池,触发编号,结果名)` 仅首次领取返回 claimed；结果名加 _key 可读对应候选。只读查询用 encounter_result 和 encounter_count。

### NPC 经历

必选 [story.memories 1.0](npc-memories.md)。`npc_remember('包名:事件键', 实例键)` 记入，`npc_forget('包名:事件键', 实例键)` 遗忘，`npc_remembers('包名:事件键', 实例键)` 只读判断。后备与随从也按实例查询；跨周目、档案共享须先绑定持久身份。

### 动态变量与 flag

变量首次写入时确定类型，之后不能改型。直接读取不存在的变量会报错；内建值和当前 StoryExecutionContext 变量是保留名。

```text
quest_stage = 1
quest_stage += 1
quest_stage -= 1
set_flag('met_heroine')
has_flag('met_heroine') and quest_stage >= 2
clear_flag('met_heroine')
del quest_stage
```

赋值和 `del` 是剧情 step，不能写在条件、函数参数、地图 action 或调试控制台中。`=` 创建变量或写入同类型值；`+=` / `-=` 只适用于已存在的 Number。`del` 清除不存在的名称时记录 Warning 并继续剧情。`set_flag(name)` 等价于写入 Boolean `true`；`clear_flag(name)` 等价于删除变量，并与裸语句共享保留名、类型和事件规则。

## 指令参考

下表使用 canonical 名称。默认值写在签名中，方括号不属于 DSL。

### 按包启用的剧情命令

[示例清单](mod-data-patching.md#按包启用引擎能力)将暂离列为必需，将改造列为可选。分别从两个事件进入下面两个段。离开第一个事件后可以正常保存、读档，再触发第二个。示例中的组名、人数、费用和几率均由内容决定。

```text
# 工坊_暂别
party_transfer('reserve', 'journey.north', 'journey_move', '*')

# 工坊_归来
party_transfer('recall', 'journey.north', 'journey_move', '*', 6)
if journey_move == 'moved'
  if has_capability('equipment.augment', '1.0')
    augment_equipment('journey_job', 6, 0.75, 3, true)
    if journey_job == 'changed'
      工匠：新词条已刻好。
    elif journey_job == 'failed_paid'
      工匠：这次没能刻好，工费已收。
  else
    工匠：欢迎归来。
```

`has_capability(id, minVersion = '1.0')` 只读查询当前组合启用的能力版本。可选声明应当逐字使用清单里的 ID 和版本，1.0 可省略版本。以下 `result` 是**文本变量名**，例如 `'journey_move'`，用变量本身对照结果。内建名、执行语境名和已存在的其他类型变量不可写。等待期间换档时旧剧情终止，不向新档写结果。

**名册**　`party_transfer(action, group, result, characterId, memberLimit = 0)`。用 `'reserve'` 将在队成员连装备移到指定组，或用 `'recall'` 将该组成员召回。主角、随行和普通后备不参与。按人物实例键指定一人，或传 `'*'` 打开菜单。组名不可空、首尾无空白；组名 `'*'` 仅用于召回所有组中**一名**成员。分组按精确名称共享，建议带包名前缀。召回容量按正式队员总数计算，0 表示不附加人数限制。结果为 `moved`、`empty`（无合格成员）、`full`、`cancelled` 或 `stale`（名册变了）。普通退队仍会卸装；用其他途径转出后备会失去分组资格。

**改造**　`augment_equipment(result, silver, chance, maxGroups, payOnFailure = false)`。从背包选择武器、防具或饰品。费用为非负整数银两，成功率为 0 到 1 的小数，上限为正整数，只计额外词条组。一组可含多个效果。候选取装备等级与周目匹配的随机词条表，排除已有组。确认前不抽样、不收费；确定成功或失败时跳过概率抽样，中间概率使用严格小于。成功才抽取词条，原有实例保留编号，普通堆叠只拆出一件。

| 结果 | 已发生的变化 |
| --- | --- |
| `empty`、`cancelled`、`stale` | 没有可选件、取消或对象过期；本请求无扣费、无改造 |
| `full`、`no_pool`、`insufficient` | 达到组数或编号上限、没有可追加的组、银两不足；无扣费、无改造 |
| `failed`、`failed_paid` | 失败。只有后者已实际扣除声明的银两，剧情不可再扣 |
| `changed` | 扣除声明费用，所选一件增加一组，之后才执行后续剧情 |

这是本档银两业务。原来的 `refine()` 仍按自己的元宝、候选和替换规则结算。

### 物品与货币

| 调用 | 说明 | 别名 |
| --- | --- | --- |
| `change_item(item_id, delta=1)` | 按正负数量调整物品。 | `item` |
| `remove_item(item_id, quantity=1)` | 移除正数数量的物品，数量不足时报错。 | `cost_item` |
| `add_random_item(item_ids, quantity=1)` | 从非空字符串列表随机选择一种并添加。 | `item_random` |
| `change_silver(delta)` | 按正负值调整银两。 | `get_money` |
| `change_yuanbao(delta)` | 按正负值调整元宝。 | `yuanbao` |

```text
change_item('青藤散', 5)
change_item('青藤散', -2)
remove_item('剧情信物')
add_random_item(['青藤散', '桐花露'], 1)
change_silver(-500)
```

### 时间与冒险状态

| 调用 | 说明 | 别名 |
| --- | --- | --- |
| `advance_days(days)` | 推进正数天数。 | `cost_day` |
| `set_round(round)` | 设置正数周目。 | — |
| `set_difficulty(id)` | 设置 `normal`、`hard` 或 `crazy`。 | `set_game_mode` |
| `set_no_regret(enabled)` | 设置无悔模式。 | — |
| `set_sect(id)` | 设置门派。 | `menpai` |
| `change_morality(delta)` | 调整道德。 | `daode` |
| `change_favorability(character_id, delta)` | 调整指定关系目标好感。 | `haogan` |
| `set_rank(rank)` | 设置江湖排名值。 | — |

```text
advance_days(3)
set_difficulty('hard')
set_no_regret(true)
set_sect('听潮馆')
change_favorability('女主', 5)
```

### 剧情状态

| 调用 | 说明 | 别名 |
| --- | --- | --- |
| `journal(text)` | 写入带当前时间快照的江湖日志。 | `log` |
| `set_flag(name)` | 写入 Boolean flag。 | — |
| `clear_flag(name)` | 删除 flag；不存在时记录 Warning 并正常返回。 | — |
| `set_time_key(key, days, story_id='')` | 创建限时剧情 key；省略 story id 时到期仅移除 key。 | — |
| `clear_time_key(key)` | 删除限时剧情 key；不存在时记录 Warning 并正常返回。 | — |
| `world_triggers(enabled)` | 开启或阻塞世界触发。 | — |

```text
journal('踏入江湖。')
set_time_key('夜探', 3, '夜探失败')
world_triggers(false)
```

### 角色成长

| 调用 | 说明 | 别名 |
| --- | --- | --- |
| `change_stat(character_id, stat, delta)` | 调整角色基础属性。 | — |
| `set_growth(character_id, growth_id)` | 设置成长模板。 | `growtemplate` |
| `scale_stats(character_id, ratio)` | 按 `0..1` 比例缩放基础最大生命、最大内力、十维属性和未分配属性点。 | — |
| `grant_points(character_id, points)` | 增加正数自由属性点。 | `grant_point`、`get_point` |
| `grant_exp(character_id, experience)` | 增加正数经验并结算升级。 | `get_exp` |
| `level_up(character_id, levels=1)` | 直接提升正数等级。 | `levelup` |
| `upgrade_external(character_id, skill_id, levels=1)` | 明确升级外功。 | — |
| `upgrade_internal(character_id, skill_id, levels=1)` | 明确升级内功。 | — |
| `upgrade_skill(character_id, skill_id, levels=1)` | 按外功、内功顺序自动分类升级。 | — |
| `maxlevel(skill_id, levels=1, once_key='')` | 永久增加指定数值的武学等级上限。同一非空 once key 只生效一次。周目加成只影响当前有效上限。剧情源码中的双参数 `maxlevel` 会按段名和技能名生成 key，显式传入空 key 时每次执行都会生效。 | `max_skill_level` |

属性名支持中文显示名或 code：`拳掌/quanzhang`、`剑法/jianfa`、`刀法/daofa`、`奇门/qimen`、`臂力/bili`、`身法/shenfa`、`悟性/wuxing`、`福缘/fuyuan`、`根骨/gengu`、`定力/dingli`、`武学点/wuxue`、`气血上限/max_hp/maxhp`、`内力上限/max_mp/maxmp`、`攻击力/attack`、`防御力/defence`、`闪避率/evasion`、`命中率/accuracy`、`暴击率/crit_chance`、`暴击伤害/crit_mult`、`抗暴率/anti_crit_chance`、`吸血/lifesteal`、`抗异常/anti_debuff`、`集气速度/speed`、`移动力/movement`。

```text
change_stat('主角', '拳掌', 10)
grant_exp('主角', 500)
upgrade_external('主角', '回澜拳', 2)
maxlevel('回澜拳', 5, 'reward.回澜拳.mastery')
```

### 队伍、学习与称号

| 调用 | 说明 | 别名 |
| --- | --- | --- |
| `join(character_id, definition_id?)` | 加入正式队伍；definition id 省略时使用 character id。 | — |
| `join_random(character_ids)` | 从非空候选列表随机加入一名角色。 | — |
| `follow(character_id, definition_id?)` | 加入随队池；definition id 省略时使用 character id。 | — |
| `leave(character_id)` | 正式队员离队并进入后备池。 | — |
| `leave_follower(character_id)` | 随队角色离队并进入后备池。 | `leave_follow` |
| `leave_all()` | 所有正式队员离队并进入后备池。 | — |
| `learn(character_id, target_id, level=1)` | 自动分类学习。 | — |
| `remove(character_id, target_id)` | 自动分类移除。 | — |
| `learn_external/internal(character_id, skill_id, level=1)` | 明确学习外功或内功。 | — |
| `learn_special/talent(character_id, target_id)` | 明确学习特技或天赋。 | — |
| `remove_external/internal/special/talent(character_id, target_id)` | 明确分类移除。 | — |
| `unlock_achievement(id)` | 解锁 `nick` 资源组中的全局称号。 | `nick` |

`learn/remove` 按外功、内功、特技、天赋顺序命中第一个同 ID Definition。外功、内功使用 level；特技、天赋忽略 level 的具体数值。需要无歧义时使用显式分类指令。

```text
join('林照溪', '林照溪.初级')
join_random(['林照溪', '许听澜'])
learn('主角', '回澜拳', 10)
learn_talent('主角', '夜辨潮声')
remove_external('主角', '回澜拳')
```

### 场景、音频与媒体

| 调用 | 说明 | 别名 |
| --- | --- | --- |
| `story(id)` | 执行另一段剧情。 | — |
| `map(id, location_id?)` | 进入地图；大地图可指定已有地点作为落点。 | `set_map`、`tutorial` |
| `shop(id)` | 打开商店并等待关闭。 | — |
| `chest()` | 打开储物箱并等待关闭。 | `xiangzi` |
| `battle(id, winStoryId = "", loseStoryId = "")` | 选择出战角色，按胜负执行指定剧情。胜利默认继续，失败默认结束游戏；只配置败北剧情时胜利参数传空字符串。 | — |
| `music(...track_ids)` | 播放单曲或非空 BGM 池。 | — |
| `sound(id)` | 播放音效。 | `effect` |
| `background(id)` | 设置世界背景。 | — |
| `video(id)` | 播放 `.ogv` 剧情视频并等待结束。 | `movie` |
| `suggest(text)` | 显示并等待剧情提示。 | — |
| `toast(enabled)` | 开启或抑制 toast 及其附带提示音（如获得物品、武学精通）；不影响显式 `sound` / `effect` 与界面操作音效。 | — |

每个地图事件必须声明在所属地点内唯一且稳定的 `id`。`once` 事件在 command 成功后按 `mapId + locationId + eventId` 记录完成状态，因此调整事件数组顺序不会改变存档语义。地图 action 可调用当前会话注册的任意 StoryCommand，不限于场景指令；世界触发在 command 成功完成且仍属于原状态后记录一次性完成状态；执行中的触发检查不会因换图递归进入，失败或取消后可重试。

```json
{
  "id": "大地图-云汀渡-守灯人",
  "action": "story('听潮馆_访守灯人')",
  "repeatMode": "once"
}
```

```text
story('听潮馆_访守灯人')
map('大地图')
map('大地图', '云汀渡')
change_silver(25)
music('音乐.渡口晨曲', '音乐.渡口暮曲')
video('视频.开场')
toast(false)
```

大地图的单参数调用优先恢复该地图已保存的位置；尚无记录时使用地图定义的
`defaultLocation`。双参数调用会跳转到目标地图已有地点并覆盖该地图的位置记忆。
地点是否隐藏或是否有可用事件不影响其作为落点。小地图不得使用第二参数，DSL
也不接受任意坐标。

### 视觉表现

| 调用 | 说明 |
| --- | --- |
| `shake(amplitude=10, duration=0.5)` | 衰减震屏。 |
| `fade(mode, duration=0.5)` | `in` 淡入或 `out` 淡出黑场。 |
| `flash(preset='white', duration=0.25, strength=1)` | 闪屏；preset 为 `white/red/gold/blue`。 |
| `filter(preset, strength=1, duration=0.3)` | 保持滤镜；preset 为 `grayscale/sepia/cold/warm/poison/night`。 |
| `clear_filter(duration=0.3)` | 清除滤镜。 |
| `distort(preset, strength=1, duration=0.3)` | 保持形变；preset 为 `ripple/wave/heat/fisheye`。 |
| `clear_distort(duration=0.3)` | 清除形变。 |
| `tint(color, strength=0.25, duration=0.3)` | 使用 `#RRGGBB` 或 `#RRGGBBAA` 染色。 |
| `clear_tint(duration=0.3)` | 清除染色。 |
| `wait(duration)` | 按真实时间等待。 |
| `intertitle(text, position='center', mode='typewriter', speed=36)` | 显示文字过场；position 为 `upper/center/lower`。 |

duration、震屏 amplitude 不得为负数，strength 必须在 `0..1`。滤镜、形变和染色分别保持到被替换、显式清除或剧情表现流程结束。

```text
fade('out', 0.6)
background('地图.渡口客栈夜景')
filter('night', 0.7, 0)
intertitle('[color=light_blue]数年之后……[/color][br]江湖风波又起')
fade('in', 0.6)
```

### 角色创建、外观与流程

| 调用 | 说明 | 别名 |
| --- | --- | --- |
| `select_sect()` | 打开门派选择并执行所选入口剧情。 | `select_menpai` |
| `input_name(character_id, default_name='')` | 打开改名 UI；目标不存在时创建到后备池。 | — |
| `select_portrait(character_id[, source_mod])` | 打开头像选择。可选包 ID 只列出该包提供、当前组合可实际应用的[局部头像](media-publishing.md)。 | `select_head` |
| `roll_stats()` | 打开主角随机属性 UI。 | — |
| `set_portrait(character_id, portrait_id)` | 设置指定角色头像。 | `head` |
| `set_model(character_id, model_id)` | 设置角色战斗模型。 | `animation` |
| `main_menu()` | 终止当前调用链并返回主菜单。 | `mainmenu` |
| `restart()` | 记录当前周目通关并重新开始游戏。 | — |
| `next_round()` | 记录当前周目通关并进入下一周目。 | `nextzhoumu` |
| `game_over()` | 终止当前调用链，记录死亡并显示失败界面；保留流程入口自动档。 | `gameover` |
| `game_complete()` | 终止当前调用链，记录当前周目通关并显示通关界面；保留流程入口自动档。 | `gamefin` |

```text
select_portrait('主角')
set_portrait('主角', 'hero_01')
input_name('主角', '辛小舟')
set_model('主角', 'male_sword')
```

### 特殊流程

| 调用 | 说明 | 别名 |
| --- | --- | --- |
| `minigame(id)` | 运行小游戏，如 `qinggong`、`dianxue`。 | `game` |
| `refine()` | 打开装备洗练流程，可替换或增加附加词条，支持白装添加首条。附加词条按组计数，最多增加至 4 条，满额仍可替换。每次消耗 1 元宝生成 8 个候选，放弃不退款；词条池耗尽时不扣费。 | `xilian` |
| `tower()` | 运行天关流程。 | — |
| `huashan()` | 运行华山论剑流程。 | — |
| `trial()` | 运行试炼流程。 | — |
| `zhenlong()` | 运行珍珑棋局流程。 | `zhenlongqiju` |
| `arena(callback_story_id='')` | 运行擂台，结束后可跳转剧情。 | — |

```text
minigame('qinggong')
refine()
arena('擂台结束')
```

### 调试控制台

控制台优先接受与内容完全相同的 DSL：

```text
change_item('青藤散', 5)
run_story('debug_visual_effects')
run_battle('测试战斗')
```

也接受一般控制台风格写法。未加引号的普通参数按 Boolean、Number、String 解析；列表用方括号，元素为同类型字面量，字符串使用单引号或双引号。允许空格、引号内逗号和方括号；列表后接下一参数时用空格分隔。变量、函数和计算表达式使用完整 DSL 调用。

```
change_item 青藤散 5
add_random_item ["青藤散", "桐花露"] 2
join_random ['林照溪', '许听澜']
run_story debug_visual_effects
run_battle 测试战斗
```

`run_story` 和 `run_battle` 仅存在于调试注册表，剧情及地图 action 不能调用。

## 别名与不兼容边界

别名与 canonical 方法共享签名和校验，不做参数重排、数值换算或旧语义适配。

- 查询：`should_finish → story_completed`、`follow_story → last_story_is`、`active_party_contains → in_team`、`haogan → favorability`。
- 业务：`item → change_item`、`cost_item → remove_item`、`item_random → add_random_item`、`get_money → change_silver`、`yuanbao → change_yuanbao`、`cost_day → advance_days`、`set_game_mode → set_difficulty`、`log → journal`、`daode → change_morality`、`menpai → set_sect`、`growtemplate → set_growth`、`grant_point/get_point → grant_points`、`get_exp → grant_exp`、`levelup → level_up`、`max_skill_level → maxlevel`、`leave_follow → leave_follower`、`nick → unlock_achievement`、`game → minigame`、`xilian → refine`、`zhenlongqiju → zhenlong`。
- 宿主：`set_map/tutorial → map`、`xiangzi → chest`、`effect → sound`、`movie → video`、`select_menpai → select_sect`、`select_head → select_portrait`、`head → set_portrait`、`animation → set_model`、`mainmenu → main_menu`、`nextzhoumu → next_round`、`gameover → game_over`、`gamefin → game_complete`。

不支持以下旧语义：

- `cost_money(amount)`：改写为 `change_silver(-amount)`。
- 反向或阈值谓词：改用普通运算符。
- `probability` 字段：改用 `chance(0..1)`。
- `learn(type, character_id, target_id)` 和 `remove(type, ...)`：改用自动分类或显式分类指令。
- 隐式主角 `head(portrait_id)`：必须显式写角色 id。
- 字符串 `toast('on'/'off')`：必须传 Boolean。
- `set_var/change_var/remove_var`：剧情中改用裸赋值、复合赋值和 `del`。

XML 转换器会把通用 `SET_FLAG/CLEAR_FLAG/SET_VAR/CHANGE_VAR/REMOVE_VAR` 转为上述状态语句；`NO_GLOBAL_EVENT` 是世界触发器开关特例。转换结果必须写入独立草稿或临时目录审查，不直接覆盖 `mods/<modId>/data` 中的正式 JSON。

常见迁移写法：

```text
not story_completed('剧情ID')
silver >= 500
current_time_slot in ['辰', '巳']
in_team('许听澜') and character_level('许听澜') >= 10
rank != -1 and rank <= 10
change_silver(-100)
join_random(['林照溪', '许听澜'])
set_portrait('主角', 'hero_01')
```

## 引擎扩展附录

`Game.Expressions` 是独立 `net11.0` 项目，仅依赖 Parlot，不引用 RPG 领域、内容加载、应用层或 Godot。语法由预构建的 Parlot Fluent parser 声明，内容装配时解析为不可变 AST，运行期不重复解析字符串。

公共入口：

- `ExpressionParser.ParseExpression`：解析任意表达式。
- `ExpressionParser.ParseCall`：要求根节点为函数调用。
- `ExpressionEvaluator`：在显式环境中同步求值。
- `ExpressionAnalyzer`：检查符号、权限、参数数量、静态类型和期望返回类型。
- `ExpressionFunctionRegistryBuilder.AddLibrary`：扫描纯函数 library。
- `AsyncExpressionCallRegistryBuilder<T>.AddLibrary<TAttribute>`：扫描异步 command library。
- `ExpressionCallRegistryBuilder<T>.AddLibrary<TAttribute>`：扫描同步调用 library。

业务扩展声明普通强类型 .NET 方法：

```csharp
[ExpressionFunction("item_count")]
public int ItemCount(string itemId) => ...;

[StoryCommand("change_item", "item")]
public void ChangeItem(string itemId, int delta = 1) => ...;
```

支持 `string`、`bool`、`int`、`double` 及对应数组/只读列表。最后一个 `params T[]` 是可变参数。异步 command 可以在末尾声明不计入 DSL arity 的 `CancellationToken`，返回 `Task`、`ValueTask` 或带 command result 的泛型版本；纯函数必须同步。

`ExpressionValue` 只用于剧情变量赋值、`contains` 等真正动态的边界。Library 通过构造函数获得会话或服务。函数、StoryCommand 和 DebugCommand 分属不同注册表，名称冲突、非法签名和跨权限调用在注册或分析阶段失败。

## 分域读写、借招和候选池

按[清单声明](mod-data-patching.md#分域状态与抽样声明)启用。示例以 river 为包 ID，剧情示例中的主角须已穿防具。

```text
# first_visit
if not state_get('river:claimed')
  sample_pool('gift', ['茶', '饼'], [2, 1], [true, true])
  change_silver(3)
  state_bool('river:claimed', true)
# teach
grant_equipment_skill('主角', equipment_key('主角', 'armor'), '华佗再世', 2)
```

- state.scoped：state_get(key) 只读；state_bool、state_number（含整数）、state_text 使用 (key, value)，键必须为本包允许剧情写入的字面量。对未声明键或已关闭的临时域访问会报错。
- skill.sources：equipment_key(characterId, slot) 查武器 weapon、防具 armor、饰品 accessory，空位或找不到角色返回空串。grant_equipment_skill(characterId, equipmentId, specialSkillId, level = 1) 需要角色仍穿戴该件、绝招定义存在、等级为正且该件尚无借招。只教一次；拆装时自动撤回或提供，不应每次穿戴都调用。
- rules.sampling：sample_pool(result, keys, weights, allowed, fallback = '', distinct = true, retries = 0, drawFixed = false)。前三张列表按索引对齐，分别为非空文本键、非负整数权重、抽中后的准入布尔值。按书写顺序跳过零权重，去重时保留首个正权重条目；总权重须在 int 范围内。命中不准入的行后移除该行并最多重抽 0 至 64 次。空池或耗尽写回退文本。单候选默认免抽。表达式参数会预先计算，资格列表应用只读条件，避免在列表中另调 chance。

## 分级表、动态选择与结算

使用下列调用的包必选 `data.tables` 1.0。定义见[配表协议](mod-data-patching.md#分级表与规则声明)。剧情、选项条件、地图和世界触发器使用同一套只读查询；字面量表键和列键在装配时核对，动态键运行时核对。

|调用|结果|
|---|---|
|`table_value(表,列,级)`、`table_null(表,列,级)`|先判 null 再取值。未声明列报错；零、空串、false 各自保留。|
|`table_row(表,级)`、`table_tagged(表,标签)`|命中行键或空串；标签存在性。|
|`table_count(表,级,组='')`、`table_target(表,级,序号,组='')`、`table_links(表,种类,目标,级)`|按有序关联计数、从 0 取目标（越界空串）、查成员资格。空组表示全部。|
|`table_calculable(表,级,原值,当前,实得)`、`table_formula(表,级,原值,当前,实得,步骤='')`|前者检查可计算性，后者返回终值、start 或指定步骤值。传入同一批只读快照；参数照常求值，别把抽数放进重复预览的参数。|

```text
# 茶单
table_pick('rainhall.tea',2,'members','menu',1,1,'cooks')
if menu == 'selected'
  cook = picked_key(menu_keys,0)
  table_exchange('rainhall.tea',2,cook,1,'order','rainhall.first')
```

`table_pick(表,级,来源,结果,最少=1,最多=1,组='',每行件数=1)`。links 返回关联 id，bag 返回 stack:条号 或 equipment:实例号，人物范围返回实例键。人物或背包须在表中列出 character 或 item 关联。组过滤关联；同一实例保留第一条。多选时逐个排除已选，达到下限后可完成，达到上限或选尽自动结束。数量不足行只提示，只有 bag 可以要求多件。返回 selected、empty、insufficient、cancelled 或 stale；附加结果变量为同名前缀加 _keys（文本列表）、_count（行数）、_quantity（每行件数）。未选中清为空列表与零。picked_key(列表,序号) 越界给空串。领取选择本身不改变库存。后续操作仍须重查资格。

`table_exchange(表,级,出战实例或空串,件数,结果,一次键='')`。无人物成长可传空串。返回 applied、partial、funds、material、full、limit、stale、single、replayed 或 conflict。附加 _count、_silver、_cost、_yield、_hp、_mp 为成交数、银两支出、原料支出、产量、气血与内力基础上限增量。拒绝时全零。同档有一次键时成功才留凭据；重放返回原凭据并标 replayed，不能据此再发一次后续奖励。换表、等级、目标或请求数复用旧键为 conflict。可重复购买用空键。结果名及其派生名须可写、类型稳定。跨包共享名由作者协调，建议加包名前缀。

## 名册、关系和时辰

必选 `rules.context` 1.0。roster_has(范围,实例,暂离组='')、roster_count(范围,定义='',暂离组='') 区分 members 出战、followers 跟随、active 两者、reserves 全部后备、recall 主动暂离、all 全部角色。仅 recall 可按暂离组过滤。related(甲,关系,乙) 查询有向关系；party_relation(甲,关系,乙,启用=true,互为=false) 一次变更，须为名册中不同的两个实例。共享关系本身不自动授予技能或装备。

shared_completed(键) 查询地图的共享完成。advance_to_slot('子') 向前到下一目标时辰，已在该时辰不动。set_slot_deadline(键,正时辰数,剧情段='',含端点=true) 从当前重新起算；不含端点则严格超过才到期，空剧情只移除期限。到期检查沿用安全点。

## 任务续接与交互结果

在使用这些命令或查询的内容包的 `mod.json` 中必选 `{"id":"story.flow","minVersion":"1.0"}`。使用 `flow_change` 第六个参数时将 `story.flow` 的最低版本提高到 `1.1`。使用配方还要必选 `data.tables` 1.0。声明属于提供剧情或事件的包，不能借用另一个包的声明。调用用位置参数，下面的默认值只说明省略末尾参数的效果。例子见[跨地点任务](story-authoring.md#跨地点任务)。

### 现实时间和运行拍数

需要本包必选 `rules.pulse` 1.0。下例中的 `courtyard` 必须换成声明包的固定 ID，编号为 0～49。计拍在前台正常游戏时由宿主驱动，按一秒一拍合并调度；一次长帧最多计一拍。只在当前包重设排期，其他编号已完成的拍数保留。拍数取整数部分且至少一次。起点为 UTC，负时间差不算达标。

```text
# begin
pulse_start('courtyard',0,3)
# claim
if pulse_ready('courtyard',0,10)
  pulse_take('courtyard',0,10,'receipt')
  if receipt == 'taken'
    change_silver(1)
```

以上需运行三拍且现实经过至少十秒。查询只读，消费返回 taken 或 waiting，消费成功只撤运行计数。未清除的标记保留在本周目，读档保留起点并从零计拍，因此可以再次达标；永久限领请配支付或奖励账本。重复设置不覆盖，第四参 true 可强制重新起算。清单项用 `pulse_clear('courtyard',0)`，清本包全部用 `pulse_clear_all('courtyard')`。不要以脚本表达式副作用代替显式消费。

### 任务与时辰

|写法|语义|
|---|---|
|`task_wait(key, stage, target, slots=0, timeoutStory='', expectedRevision=0, expireAtDeadline=true)`|登记待办并立即结束当前脚本，包括同脚本的上层 call。后继是独立段名，可在另一个文件。正时辰数和到期段须成对出现。|
|`task_status(key)`、`task_stage(key)`、`task_revision(key)`|查状态、阶段、轮次。不存在时分别返回 `missing`、空串、0。只读。|
|`task_ready(key, stage)`|阶段相同、仍为 waiting 且未到期才为真。用于地图和选项过滤。|
|`task_resume(key, stage, result, revision=0)`|先认领再执行后继；正常返回时把结果写入指定的文本变量。|
|`task_cancel(key, stage, result, revision=0)`|关闭未到期的匹配任务，移除期限，不执行后继。|

- 键、阶段、段名使用非空、首尾无空白的文本。任务键在当前存档内共享，建议带包名前缀。任务状态依次为 `waiting`，以及三种结束之一：`completed`、`cancelled`、`timeout`。关闭后仍保留阶段和轮次。
- 首次登记传 0，生成第 1 轮。同键等待中或预期轮次不匹配时，登记无效，仍然结束脚本，不会顺延期限。重开或接下阶段时传**已闭合的旧轮次**；新轮次加一。相反，续接和取消的 0 表示接受当前匹配阶段；旧按钮或固定轮次入口应传当初记录的正轮次。
- 续接与取消依次排除 `missing`（无记录）、`stale`（阶段或轮次不同）、`closed`（已关闭）、`due`（已到时）。取消成功写 `cancelled`；续接成功写 `completed`，若后继又将同键置为待办则写 `waiting`。终局或换档停止当前流程。
- 第七个参数须由调用包必选 story.flow 1.2。默认 true，截止时刻一到即过期；false 允许在截止时辰内交付，须有正期限。可选[公开待办与行动提醒](task-reminders.md)。
- 地图交互先计移动及操作耗时，再执行动作。到期后，任务仍可能显示 waiting，但已不可续接；安全点执行到期段一次。挂起后可以在安全点保存，读档从任务记录恢复。不会回到 `task_wait` 的下一行，也不会把挂起段及尚未返回的 call 记作完成。独立的地图 once 标记仍按外层动作提交。
- 任务完成只表示后继正常执行。后继中取消交易、合法拒付或背包已满都可能正常返回。要允许重试，先确认业务成功再续接，或由后继显式登记下一轮。

### 菜单、报价与收支

必选 [text.languages 1.1](language-packs.md#给剧情加语言键) 后，`flow_choose` 的提示和各个标签字面量可写 `'@loc(键)'`。`flow_exchange` 在 timeoutMs 后、`buy_offer` 在 result 后可再传 `prompt='', confirm='', cancel=''`。附加文字不会取代真实报价或改变确认序号。

`flow_document(文卷键, 结果变量名)` 等待玩家合卷。两个参数均用文本字面量，例如 `flow_document('folio:case','folio_result')`。调用包还须必选 [ui.documents 1.0](reading-documents.md)。目标支持 game，来自本包或直接依赖。结果变量须可写、类型为文本；普通返回写 closed，选择出口写该出口键。卷内展开、打听和局部刷新不续跑剧情。

`flow_choose(result, prompt, keys, labels, timeoutMs=0)` 按给定顺序显示单选项。所属包必选 `story.flow 1.3` 后可在超时后追加一列等长文本作为排序键。例如 `flow_choose('pick','武学',['a','b'],['甲','乙'],0,['zhang','an'])` 按序数比较，乙在前，确认首项返回 b；同键保留原先后。拼音或缺拼音时的原名、等级前缀、系别由作者按筛选生成。译文重绘只更新相应原行，不把译文当排序键。两张文本列表一一对应，键非空、不重复，文字可以相同。确认返回 `selected` 及 `结果名_key`；取消、超时、空列表分别返回 `cancelled`、`timeout`、`empty`，并把键清为空串。空列表不打开面板。菜单和报价的超时单位是实际毫秒，0 表示不自动超时，不消耗游戏时辰。需要按人物或背包实例复核、多选时使用 [table_pick](#分级表动态选择与结算)。

```text
# 渡口_茶摊
flow_choose('ferry_menu','要带干粮吗？',['buy','leave'],['看看价钱','先赶路'],15000)
if ferry_menu == 'selected' and ferry_menu_key == 'buy'
  flow_exchange('ferry.snack',1,'',1,'ferry_order','ferry.first',15000)
  if ferry_order == 'applied'
    ferry_cakes = ferry_order_yield
```

`flow_exchange(table, level, actor, quantity, result, once='', timeoutMs=0)` 使用 [table_exchange](#分级表动态选择与结算) 的配方、成交件数、返回码和明细字段，增加确认及 `cancelled`、`timeout`。先算可成交量；拒绝或旧收据直接返回。确认时复核目标、资格、金额、实际消耗和发放的堆栈与修订，原报价失效则返回 `stale`。某级 `cost` 或 `yield` 为零时，对应物品的库存变化不影响确认。只有 `applied` 和 `partial` 是本次成交。一次键重放 `replayed` 返回历史明细，不弹确认、不再交付。取消与超时不产生收据。

`flow_change(kind, target, delta, result, allowPartial=false, once='')` 用于单项立即收支。种类写字面量 `'silver'`（目标空串）或 `'item'`（物品定义键，仅背包堆叠）。整数正增负减，返回 `applied`、`unchanged`（请求为零）、`funds`、`material` 或 `full`。显式允许部分扣除且尚有余量时可返回 `partial`，增加时不部分发放。附加 `_requested`、`_actual`、`_before`、`_after`，前两项保留正负号。不要再扣配方已经收取的费用。

```text
flow_change('silver','',-100,'fare',true,'pier.ticket')
if fare == 'applied' or fare == 'partial'
  paid_now = -fare_actual
```

省略一次键或传空串允许重复收支。非空键不能有首尾空白；使用包名前缀，按业务分配，配方和单项收支共用本档键。上例若只有 30 两，首次扣 30、返回 `partial`，以后补足余额也不会追扣 70 两。按下表处理结果：

|情况|本次返回|一次键|
|---|---|---|
|实收或实付非零|`applied` 或 `partial`，`_actual` 为实际增减|保存凭据|
|零请求、余额不足以成交、物品不足以成交、无法装下|`unchanged`、`funds`、`material` 或 `full`|未占用，可以重试|
|已成交，再次提交相同种类、目标、增减量和部分扣除开关|`replayed`|保留原凭据，允许换结果变量名|
|已成交，改了上述参数或改用配方|`conflict`|保留原凭据，不再扣发|

单项收支重放或冲突时，`_requested` 是本次请求，`_actual` 为零，`_before`、`_after` 都是本次当前值。配方的 `replayed` 仍返回首次成交明细。读回成交前的存档或另开周目没有这笔凭据。

结果参数传变量名，如 `'ferry_order'`。所有派生名须可写且类型一致。业务拒绝可在剧情中判断；错误参数、变量冲突和未声明目标是错误，不能当作合法零变化。

## 角色标记

剧情所属包必选 rules.foundation 1.0。在 [rule-bindings.json](mod-data-patching.md) 的 marks 中声明标记，字面量引用在装配时校验。角色参数传实例键；授予和切换只对在队成员生效，查询也可读取随从与后备。结果参数是可写文本变量名。

```text
award_mark('guest','badge','story','grant_result')
if has_mark('guest','badge',true)
  entered = true
activate_mark('guest','badge',false,'off_result')
```

award_mark 的 route 为 story 或 book。书授只在满足条件且授予成功时从背包扣一本；剧情不耗书。返回 applied、owned、missing、forbidden、limit 或 material。activate_mark 返回 applied、unchanged 或 missing，开启互斥项会关闭同组其他项。has_mark 的第三参默认为 false（已持有），true 表示还须启用。开关不会遗忘角色本来学会的同名技能。

## 成长、突破与装备改造

按[数据说明](mod-data-patching.md)声明能力。下例的 `pine_visitor` 是队伍实例键，配方和选项使用数据键。结果名为文本，连同下列后缀变量一起预留。

```text
growth_choose('pine_visitor','class','choice')
if choice == 'applied'
  study = growth_value('pine_visitor','credit:study')
breakthrough('pine_visitor','pass_result')
forge_equipment('pine_sew','sew','pine_visitor')
if sew == 'changed'
  paid = sew_silver
```

- `growth_value(actor,key)` 返回数值。键为 points（自由点）、credit:分类键、experience（当前等级进度）、external、internal（容量）、external_excess、internal_excess（超额数）。
- `growth_choose(actor,group,result)` 先选再预览确认。applied 或 owned 分别表示刚完成、此前已完成；`result_key` 为选项 id，其他结果为空串。missing 缺角色或方案选项，empty 当前无可选项，insufficient 点数不足，capacity 超限，full 赠品无法入包。
- `breakthrough(actor,result)` 确认当前门槛。applied 已交付，missing 无待突破项或到顶，locked 经验或周目未达，insufficient 支付不足。
- `forge_equipment(recipe,result[,actor])` 省略角色时选背包条目，提供角色时只改其对应槽的指定装备。changed 成功，failed_paid 失败有支出，failed 失败无支出。empty 背包无目标，missing 配方或穿戴目标不存在，rank 起始阶不符，locked 无可改组，full 超组数或编号耗尽，insufficient 费用不足，no_pool 候选不足，unchanged 无变化，conflict 新组边界冲突。返回 `result_instance`（单件键，未拆栈时可能为条目标识）、`result_silver`、`result_material`（实际支出，均取正数或零）、`result_before`、`result_after`（阶位与额外词条文本）。剧情按结果与实际支出分支，无需再次扣费。

三个交互都可返回 cancelled（取消）或 stale（同一会话内条件过期）；读档等导致请求失效时，旧请求不能向新状态写回。

### 联合购买与高级改造

[联合付款和高级改造](payments-and-refining.md) 列出 `buy_offer`、`offer_paid` 与 `forge_equipment` 的可选高级报价、实际收支、保留结果及自动存档语义。

### 训练受益与成长

剧情所属包必选 `rules.training` 1.0。四个参数都是固定文本。例：

```text
train_growth('qinggong','leader','threshold','accumulate')
train_growth('dianxue','hero','clip','clear')
```

沿用轻功（整秒 × 2）或点穴（实际得分）操作与奖品；每种训练在本档保有自己的练习点。hero 取主角，leader 取本次队首；仅按该人的基础身法或臂力判断。达标清点且一局只加一次。clip 把增量裁到训练上限，threshold 在起始值低于上限时完整加 5，例如上限 100 时从 99 到 104。开始已满则不升，clear 清点、keep 不动、accumulate 累积本局值。回调受当前档案与受益人约束。可在同一故事分支择一调用，勿再用 minigame 二次发奖。

原有 minigame 仍按主角及 clip 结算，轻功达限 keep、点穴达限 clear。此项不改变原界面的碰撞、速度、计分或物品清单。

轻功需自定奖池时改用 `train_lightness('leader','clip','keep','held')`，第四项为可写数值变量。它完成一次轻功、上述成长及成长提示，返回非负整秒数 held，跳过内建评价和赠品。按 held 用 if / elif、table_target、sample_pool 选本包奖励，再用 change_item 发放。受限奖励可用本档标记过滤。内建奖励路径与这条路径二选一。

### 只读武学档案统计

剧情或地图动作所属包必选 `rules.skill_records` 1.0。只读当前主游戏档案的 SkillMaxLevelBonuses，不取人物已学列表，也不读取其他主游戏。存的是加值；只统计字典实际存在的记录，缺项不会自动登记。示例：

```text
counted = skill_records('count')
total = skill_records('sum',10)
quota = 0
if counted > 200
  quota = skill_records('ceil_mean',10) - 13
item_limit = 10 + skill_record_bonus('art')
```

模式和非负整数基数必须是字面量。基数默认 0，sum 和 ceil_mean 每项加一次基数后分别求和、用整数商和余数向上取整；空组均为零，超过安全整数范围的总和拒绝。count 只计现有记录。单项查询缺键返回 0。示例常数及资格分支由作者选择，实际教学、突破与封顶仍按相应领域规则结算。
