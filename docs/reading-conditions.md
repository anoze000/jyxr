# 通用条件、全局变量与上下文 · ui.conditions 1.0

同一条判断可以在多个剧情分支和界面之间共享。例如“档案已有两页，且玩家允许显示批注”。计数来自主游戏的档案，是否显示来自玩家偏好。读取这两项不必载入游戏槽。F62 交付条件定义、装配、查询与剧情调用；[高级文本与动态模板](reading-text.md)可用同一快照决定分支并读取变量。

## 从一条条件开始

在定义或调用条件的包中，把 `{"id":"ui.conditions","minVersion":"1.0"}` 加到 mod.json 的 capabilities。仅定义只读条件可使用 saveImpact none。拥有状态还须必选 [state.scoped 1.0](mod-data-patching.md#分域状态与抽样声明)，按原协议设置存档影响、写入者和作用域。示例清单（`river` 换成主游戏 ID）：

```json
{
  "id": "songwind",
  "name": "松风问卷",
  "version": "1.0",
  "type": "addon",
  "dependencies": [
    "river"
  ],
  "saveImpact": "gameplay",
  "capabilities": [
    {
      "id": "ui.conditions",
      "minVersion": "1.0"
    },
    {
      "id": "state.scoped",
      "minVersion": "1.0"
    }
  ],
  "states": [
    {
      "key": "pages",
      "scope": "profile",
      "type": "int",
      "initial": 0,
      "writer": "story"
    },
    {
      "key": "notes",
      "scope": "preference",
      "type": "bool",
      "initial": true,
      "writer": "story"
    }
  ]
}
```

在本包 data/conditions.json 写数组：

```json
[
  {"id":"ready","contexts":["title","game"],
   "when":"state_get('songwind:pages') >= 2 and state_get('songwind:notes')"},
  {"id":"open","contexts":["title","game"],
   "when":{"if":"not condition('songwind:ready')","then":false,
           "elif":[{"if":"is_title","then":true}],
           "else":{"if":"has_input('sealed')","then":"not input_bool('sealed')","else":true}}}
]
```

在 [.story](story-authoring.md) 中用 condition 取布尔值。例如首次记入两页，下次进入时关闭批注：

```text
# songwind_visit
if condition('songwind:open')
  state_bool('songwind:notes', false)
else
  state_number('songwind:pages', 2)
```

- id 在本包内唯一，各段用英文字母、数字、下划线或连字符，点号分段。引用写完整的 `包名:键` 文本字面量。跨包读取状态或条件时，使用方须直接依赖来源包。不同包同名并存。可选能力或其他包声明不替代本包必选项。
- contexts 是非空且不重复的列表。when 可用布尔值、布尔表达式字符串或嵌套对象。if 为布尔表达式字符串，按 if、各个 elif 的先后取首个命中项。then、else 必填，可继续嵌套；elif 数组可省略。表达式支持算术、比较、括号、and / or / not、in、三元条件和 floor。按[表达式参考](game-dsl-v3.md#条件表达式)的类型和短路规则执行。
- 装配会解析所有分支。被引用的条件必须覆盖调用方全部 contexts。一个 title 和 game 共享的条件不能直接读取 silver，即使前面有 is_game。可拆出游戏专用条件，或由调用方提供局部输入。禁止循环；具名引用链和单个 elif 列表上限各 64。剧情、地图和世界触发的 condition 调用限 game，装配时检查来源、固定键与权限。

## 读取范围

|上下文|读取内容|
|---|---|
|title 标题|已加载的档案 profile、偏好 preference、当前会话 session，玩家设置 auto_save、typewriter，档案元宝 yuanbao，已装配的常量与调用方提供的输入。|
|game 游戏中|含标题可用的数据，另有 save、round 和已开启的 challenge、battle、action、hit；可读取当前游戏变量、剧情记录、队伍和物品。|
|history 回看|只用传入的历史输入、字面值、上下文判断及同样支持 history 的条件，不能读取当前档案、背包、角色、偏好或变量。|

is_title、is_game、is_history 标识本次读取环境。键、人物、物品和剧情 ID 用固定文本。下表查询用于 conditions.json，剧情本身按原 [DSL](game-dsl-v3.md) 调用 condition 和其他指令。

|读取|说明|
|---|---|
|state_get('包名:键')、has_state('包名:键')|类型和初值取已启用包的 states，未写入时读初值，不生成记录。has_state 判断声明对应的域是否开启。先用 has_state 守卫临时域；未知状态装配报错。|
|constant('键')、has_constant('键')、constant_is_null('键')|须本包必选 data.constants 1.0。存在、显式 null、0、false、空串分别处理。直接读未知键在装配时失败；对可空常量先判空再读。|
|has_input('键')、input_bool / input_number / input_text|当前页面或调用方传入的本地值。剧情调用来自执行上下文。回看由调用方传入当时可公开的值。|
|has_var('名')、story_bool / story_number / story_text|game 专用，读取动态剧情变量。缺少可选变量时先用 has_var 判断。|
|npc_remembers('包名:事件键', 实例键)|game 专用，必选 [story.memories](npc-memories.md)。实例键可用固定文本、story_text 或 input_text。查询只读当次快照。|
|related('源实例','关系','目标实例')|game 专用，必选 rules.context，三个键均为固定文本。读取有向关系，可同时用于[叙述和见闻](encounters.md)。|
|silver、round、difficulty、sect、morality、rank、elapsed_days、current_map、current_time_slot、friend_count|game 专用，沿用剧情内建读数。|
|story_completed('段名')、in_team('人物ID')、item_count('物品ID')|game 专用。检查已完成剧情、在队成员、可堆叠物品数量；装配时检查对应定义。|

动态输入和剧情变量的实际类型在读取时核对。写入只走原业务指令。条件不接受 chance、设置变量、发奖或调用任意命令，短路跳过的分支也不能包含非法调用。未命中分支中的合法表达式不会执行。

## 界面接入

```csharp
var frame = session.Conditions.Capture(ReadingContext.Title);
if (!frame.TryEvaluate("songwind:open", out var open, out var diagnostic))
{
    // 报告 diagnostic 并走不可用路径，不能把求值失败当作作者的 else。
}
```

一次刷新使用一份快照，状态改变后重新 Capture。相同键在快照内复用结果。更换状态或档案、会话退役、关联临时窗口更替时，旧快照不可继续求值。IsCurrent 检查生命周期，不能替代提交前重查资格。Evaluate 在缺值、错型或上下文失效时抛出诊断；TryEvaluate 用返回值区分失败和条件为假。标题只走 Title，上层不得将临时创建的初始队伍当成已读档数据。
