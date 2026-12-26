# 剧情源码编写指南

剧情使用 UTF-8 编码的 `.story` 文件，放在 MOD 的 `data/stories` 下，可按子目录组织。游戏加载内容时自动调用 `Game.StoryDsl` 编译源码，按 MOD 顺序装配生效剧情段。编辑完成后，重新启动游戏并加载该 MOD 组合即可验证。

第一次组合使用标题、词条、剧情选项、见闻和限时任务，可从[两个独立扩展的编写与复查](reading-walkthrough.md)开始。

编译器入口为 [StoryCompiler](../src/Game.StoryDsl/StoryCompiler.cs)，表达式语法统一复用 `Game.Expressions`。

完整命令和查询见 [游戏内容 DSL v3](game-dsl-v3.md)，目录、加载顺序和已有剧情的修改方式见 [MOD 数据补丁](mod-data-patching.md)。

已有剧情 XML 可通过 .NET 工具 `tools/StoryXmlConverter` 转成 `.story`，用法与分支复核要求见[旧 MOD 迁移指南](legacy-mod-migration-guide.md#5-将剧情-xml-转成-story)。

需要共用条件文字、变量、样式或译文时，见[高级文本与动态模板](reading-text.md)。显式启用后用整句 `掌柜：@text(paper:purse)` 引用已声明的模板。

要把普通对白、选项或命令中的展示文字放进可编辑语言文件，必选 `text.languages` 1.1，使用 `掌柜：@loc(shop.welcome)`。见[剧情语言键、称谓与菜单示例](language-packs.md#给剧情加语言键)。

## 最小示例

将下面内容保存为 `data/stories/客栈.story`。地图事件的 `action` 可以通过 `story('客栈_问候')` 发起这段剧情。

```text
# 客栈_问候
掌柜：客官需要什么？
- 打听消息
  call 客栈_消息
- 离开
  return

# 客栈_消息
掌柜：听说城外来了位侠客。
已听客栈消息 = true
return
```

MOD 装配后的脚本 ID 为 MOD ID 加上相对路径并去掉 `.story`，例如 MOD `inn-addon` 的 `支线/客栈.story` 对应 `inn-addon/支线/客栈`。剧情执行入口使用段名，例如 `客栈_问候`。调用和跳转可以跨文件，也可以引用依赖 MOD 的段。

每个 MOD 内段名必须唯一。addon 可以提供同名段，整体替换先加载 MOD 的该段，其他段继续生效。加载报告记录每次替换的双方 MOD 和源文件。最终运行目录每个段名只对应一个生效段，详细装配规则见 [剧情源码目录](mod-data-patching.md#剧情源码目录)。

## 空白、注释与剧情段

- 段头以顶格 `#` 开始，段名取其后整行并裁剪首尾空白。
- `# 开始`、`#   开始` 和行末带空格的 `# 开始` 具有相同段名。
- 段内顶层语句也顶格，分支体使用 2 个空格缩进一级。空行可用于组织内容。
- 代码行禁止 Tab，缩进必须是 2 个空格的整数倍。嵌套深度上限为 128 层。
- 字符串外的 `//` 开始行注释，字符串中的 `//` 保留。文件可以带 UTF-8 BOM，也支持 LF 和 CRLF 换行。

```text
// 客栈入口
# 客栈_入口
if silver >= 10
  change_silver(-10) // 扣除住宿费
```

段名本身是稳定 ID。更名时需要同步检查地图、世界触发、指令和存档完成记录中的引用。

## 对白与展示

```text
许听澜：渡口的灯亮了！
许听澜 : 渡口的灯亮了！
：只有文本
许听澜：
```

对白支持英文和中文冒号，冒号左右的空白会被裁剪，角色名和正文都可以为空。Godot BBCode 可以写成 `[color=red]文本[/color]`，换行使用 `[br]`。

发言人、对白正文、选项提示和选项文字支持 `$变量名$`，展示时读取当前表达式环境中的内建值、执行上下文及动态剧情变量。保留 `$MALE$`、`$FEMALE$` 和 `$ZHENLONG_LEVEL$`。未知占位符原样展示，不解析其中的函数或运算，不递归替换变量值，也不改写命令参数。

```text
声望 = 3
掌柜：你有 $silver$ 两银子，声望 $声望$。
```

对白后紧跟同级选项时，该对白成为整组选择的提示。选择样式可以在提示正文开头声明，当前游戏支持 `regular` 和 `bold`。

```text
掌柜：[#style=bold]客官需要什么？
- 打听消息
- 离开
```

标签中的 `style`、`=` 与样式 ID 周围可以有空白。同一条选择提示最多配置一个标签。普通对白或选项自身配置展示标签时会产生编译错误。

## 命令与控制流

命令必须写成完整函数调用，参数中的字符串支持单引号和双引号。单引号通常更便于阅读。

```text
change_silver(100)
change_item('青藤散', 2)
```

跨文件使用 `call` 和 `jump` 时，等待操作按**当前段**所属包的声明处理。例如主包调用扩展包覆盖的对白段，扩展包可以单独启用 `story.flow`；返回主包后继续按主包规则处理。同一段名由多个包提供时，使用最终生效的文件。

控制流使用独立语句，目标段名直接写在关键字之后。为防止失控的递归和跳转，运行时限制步骤块同时嵌套 32 层（含顶层、call 和分支）；连续执行超过 8,192 个非对白、非选项、非战斗步骤时报剧情错误。正常的对白、选择和战斗会重置连续步数。

```text
call 公共片段
jump 结局

# 公共片段
旁白：这段内容可以重复调用。
return

# 结局
旁白：故事结束。
```

- `call` 进入目标段，该段自然结束或执行 `return` 后回到调用点的下一条语句。
- `jump` 强制转移到目标段。
- `return` 结束当前调用段，顶层执行时结束当前剧情流程。
- `jump` 和 `return` 后继续出现同一块中的语句会产生不可达代码错误。

`maxlevel('技能名', 等级)` 在编译时向调用模型补充第三个参数，值为 `'当前剧情段名_技能名'`。技能名必须是字符串字面量。显式填写第三个参数可以固定奖励 key，编译器会保留该值。

```text
maxlevel('听潮剑法', 1)
maxlevel('听潮剑法', 1, '客栈支线_武学奖励')
```

## 变量与条件分支

```text
任务进度 = 1
门派声望 += 2
门派声望 -= 1
del 临时标记

if item_count('小刀') >= 1 and silver > 100
  旁白：行囊充足。
elif silver > 10
  旁白：还能买些补给。
else
  旁白：需要先赚些盘缠。
```

赋值和删除只能作为独立语句。变量的可写范围、类型及缺失值处理由游戏运行时决定。复合赋值在编译时归一化为读取原值后再写入，例如 `count += 2` 生成值表达式 `count + (2)`。

表达式可用于条件、赋值值和函数参数，运算符、内建变量及纯函数以 [条件表达式参考](game-dsl-v3.md#条件表达式) 为准。`if / elif / else` 依次判断，最多执行其中一个分支，分支内可以嵌套其他语句。

## 选择分支

要按条件锁定、显示帮助或让玩家按数字选择，见[剧情选项与动态菜单](story-options.md)。

`- 文本` 必须依附前面的提示对白。提示和选项处于同一缩进层级，选项体再缩进一级。空选项体合法。

```text
掌柜：客官需要什么？
- 离开
  return
- 打听消息 if not has_var('已听客栈消息')
  call 客栈_消息
if silver >= 10
  - 住宿
    change_silver(-10)
elif silver > 0
  - 询问便宜住处
else
  - 请求赊账

if has_var('secret_shop')
  - 查看隐藏商品
```

普通选项、单项尾缀 `if` 和条件分支块按源码顺序组成整组选择。每个新的 `if` 开启独立条件链，紧随的 `elif / else` 属于同一链。用于选择的条件分支体只能包含缩进的 `- 选项`，每个选项可以继续包含命令、条件、对白或其他选择。

尾缀 `if` 需要与前面的文本用空白分隔。引号或 BBCode 方括号内的 `if` 保持为文本。所有条件过滤后没有可见选项时，运行时会报告剧情执行失败。

## 战斗结果分支

```text
battle 入门试炼
- win
  旁白：试炼通过。
- lose
  旁白：再接再厉。
- timeout
  旁白：试炼结束。
```

战斗 ID 必须对应已装配的战斗定义。结果名只支持 `win`、`lose`、`timeout`，每种结果最多声明一次。结果分支体缩进一级，可以为空，也可以省略全部结果分支。

配置了[战斗模式](battle-modes.md)后，用 `battle_entry 入口ID` 替换战斗头，沿用相同结果分支。普通 `battle` 始终按战场 ID 启动。剧情包必须自己声明 battle.modes 和 story.flow。 声明 [1.1 选人布阵](battle-deployment.md)的入口另须写 `- cancel`，处理取消与资格不足。 配置 [1.4 特殊胜负](battle-objectives.md) 后，入口另可写 `- draw` 和 `- surrender`；认输优先走专属分支，平局或超时缺少相应分支时走 lose。[AI 行动候选](battle-candidates.md)的定义包和剧情调用包须各自必选 battle.modes 1.6。启用[AI 策略](battle-strategy.md)时各自必选 1.7。

[1.8 连续挑战](battle-series.md)在 battle_entry 下可缩进写 count、select、result。必须提供 win、lose、cancel，整组只返回一次剧情。[1.9 关间暂停](battle-carry.md)后从同一入口继续；把报名、扣费放在入口外，避免再次进入时重做。

[1.11 入口奖励](battle-rewards.md)在胜利分支前发放。用 battle_granted 查询本次实得，封顶仍走 win。结果变量和对白只用于提示与分支，同一奖励不要再用剧情发一次。

## 跨地点任务

在这个例子里，送信人有三个时辰可以去西岸。领取、交付和放弃是三个独立入口。使用它们的包须在 `mod.json` 的 `capabilities` 数组中声明 `{"id":"story.flow","minVersion":"1.1"}`，存档影响至少为 `gameplay`。

```text
# 渡口_接信
if task_status('ferry.letter') == 'missing'
  task_wait('ferry.letter','west','渡口_交信',3,'渡口_逾期')

# 渡口_西岸
task_resume('ferry.letter','west','ferry_result',1)
if ferry_result == 'closed'
  船夫：这封信已经处理过了。

# 渡口_放弃
task_cancel('ferry.letter','west','ferry_cancel',1)
```

把下列后继放在另一个 `.story` 文件也可以：

```text
# 渡口_交信
flow_change('silver','',7,'ferry_pay',false,'ferry.pay')
if ferry_pay == 'applied'
  船夫：七两酬金，请收好。

# 渡口_逾期
ferry_late = true
```

这里用 `ferry.letter` 区分任务，用 `ferry.pay` 标记这笔报酬。交付后再进发奖段，`ferry_pay` 是 `replayed`，`ferry_pay_actual` 是 0。要让每轮任务都能发奖，可在键中加入任务轮次。需要每次都能重复收支时，省略最后两个参数，最低版本可用 1.0。

地图也可以直接将东岸的 `action` 设为上面的 `task_wait(...)`，西岸用 `task_ready('ferry.letter','west')` 作为 `when`，动作用 `task_resume(...)`。点击会耗时，进入交付段前还会核对期限。到期派发、取消、重复交付都不会重新发钱。挂起离开脚本后可以存档，续接从指定段的开头开始。不要把交付写在等待命令的下一行。

业务需要先问玩家时，用 [flow_choose 与 flow_exchange](game-dsl-v3.md#菜单报价与收支)。取消是可处理的结果；换档和终局使原请求失效。保留原本的必答选项用普通选择分支。

## 加载、诊断与内部表示

`Game.Content` 的两个目录加载入口共用 [StorySourceReader](../src/Game.Content/Loading/StorySourceReader.cs)。MOD 加载通过 [StoryContentCatalog](../src/Game.Content/Loading/StoryContentCatalog.cs) 装配类型化剧情段，按同名段整体替换。内容装配完成后，统一校验最终生效段的跨文件引用、内容引用和主 MOD 的开局剧情入口。

编译遇到首个错误即中止该次内容装配，错误包含源文件路径、行列，并在语句解析阶段附带剧情段名。修正源码后再次加载即可重新编译。

编译器直接返回 `Game.Core.Story.StoryScript` 和各类 `StoryStep`。命令中的 `ParsedCall`、变量值与条件中的 `ParsedExpression` 复用 `Game.Expressions` 的解析结果，并保留源码位置上下文。命令的 `Source` 保留作者输入，`maxlevel` 的隐含奖励 key 直接补入调用语法树。普通分支对应 `BranchStep`，选择由有序的 `ChoiceOptionsBlock` 和 `ChoiceBranchBlock` 组成。

`ContentPackage` 承载 JSON 定义。目录与 MOD 加载入口分别读取定义文件和剧情源码，在 `LoadFromPackage` 中将两者装配成最终仓储。剧情运行模型只保存段和步骤。

开发验证使用以下命令。

```powershell
dotnet test tests/Game.Tests/Game.Tests.csproj --filter 'FullyQualifiedName~StoryCompilerTests|FullyQualifiedName~ModSystemTests'
dotnet build src/Game.Godot/engine-free-rpg.csproj
```
