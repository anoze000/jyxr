# 标题菜单与进入游戏前的交互 · ui.title 1.0

想给标题加一枚随档案记录变化的“藏书阁”，可在主游戏或扩展中声明 titleNavigation。只改题字、背景、按钮尺寸或简单换标签，仍用[旧菜单与样式](launcher-and-title.md)。原版不需要新声明。

## 从一个能打开的菜单开始

示例包名 pavilion，`river` 换成主游戏 ID。以下是 mod.json，首页含新游戏和一个子目录，子页含读档和设置。右下角分别保留切换 MOD 与返回上页。

```json
{
  "id":"pavilion","name":"亭前","version":"1.0","type":"addon",
  "dependencies":["river"],"saveImpact":"none",
  "capabilities":[
    {"id":"ui.title","minVersion":"1.0"},
    {"id":"ui.buttons","minVersion":"1.0"},
    {"id":"ui.rich-text","minVersion":"1.0"}
  ],
  "titleNavigation":{
    "root":"home",
    "pages":[
      {"id":"home","buttons":["pavilion:begin","pavilion:more"],"fallback":"mods"},
      {"id":"options","buttons":["pavilion:load","pavilion:options"],"fallback":"back"}
    ],
    "routes":[{"id":"openMenu","action":"page","page":"options"}]
  }
}
```

data/reading-texts.json：

```json
[
  {"id":"begin","contexts":["title"],"fallback":"启程","parts":["启程"]},
  {"id":"more","contexts":["title"],"fallback":"更多","parts":["更多"]},
  {"id":"load","contexts":["title"],"fallback":"追忆","parts":["追忆"]},
  {"id":"options","contexts":["title"],"fallback":"设置","parts":["设置"]}
]
```

data/reading-buttons.json：

```json
[
  {"id":"begin","contexts":["title"],"label":"pavilion:begin","action":[{"return":"start"}]},
  {"id":"more","contexts":["title"],"label":"pavilion:more","action":[{"return":"openMenu"}]},
  {"id":"load","contexts":["title"],"label":"pavilion:load","action":[{"return":"load"}]},
  {"id":"options","contexts":["title"],"label":"pavilion:options","action":[{"return":"settings"}]}
]
```

## 加入动态内容

1. 在按钮定义包中必选 [ui.buttons](reading-buttons.md) 与 [ui.rich-text](reading-text.md)。使用条件或变量再必选 [ui.conditions](reading-conditions.md)；提示需要该按钮的来源包必选 [ui.inspection](reading-inspection.md)。使用者按包 ID 直接依赖提供者。所有入口、流程和对应模板都要覆盖 title 上下文。
2. 分别定义 visible、enabled、label、hint、action。条件可嵌套。标签可在不换按钮的情况下改动局部文字、数值与强调样式。提示可独立选择点击、立即或延时，支持词条嵌套。确认框也可点查。打开设置或其他整页时收起旧说明。
3. 读档案 profile、玩家偏好 preference、本次 session、配置常量、auto_save、typewriter 等。标题不会提供当前角色、任务、战斗、最近存档或自定义 input。需要局部值的共享模板必须提供 has_input 兜底。状态读取遵守原先的跨包与写入权限。
4. 返回结果由标题宿主执行。可先用 ask 询问，yes、no 分别给出动作；取消或超时终止。确认期间资格、已选分支或提示问题变化时，要求重新选择。进入新游戏后按正常开局流程交给剧情。普通文字、图片和返回键都不会被当作可执行代码。

|按钮 return 结果|进入位置|
|---|---|
|start / load|默认新游戏或读档面板。|
|music / settings / mods|音乐欣赏、游戏设置或启动器。设置使用已有设置页面及保存规则。|
|back / completed|回到上一级，首页退到启动器；completed 留在本页重新求值。流程自然结束也可留在本页。|
|自定键|在 routes 中按 id 定义目的地。与上述键不得重名。同一个 action 可以有多个目标。|

三种命名目标示例，使用实际存在的页面、图片和剧情段替换示例值：

```json
[
  {"id":"shelf","action":"page","page":"options"},
  {"id":"mountain","action":"gallery","images":["river/peak"]},
  {"id":"prologue","action":"start","story":"my_opening"}
]
```

打开[无存档说明卷](reading-documents.md)可用 `{"id":"read","action":"document","document":"pavilion:guide"}`。标题包也须必选 ui.documents 1.0，目标须来自本包或直接依赖并支持 title。合卷时回到发起按钮。

gallery 需要非空图片键列表；缺图可返回。start 指定的开局剧情段必须来自本包或直接依赖，按已装配的段 ID 查找。返回已打开的页面会回到该层。不同页面可复用同一个按钮，同页用完整键区分同名按钮。

## 仅在提交时记入偏好

例如让玩家点“标记已读”。包须必选 state.scoped，遵循[状态声明](mod-data-patching.md)的 saveImpact 要求。下列片段放在提供动态标题的包内，按钮也须属于该包，且列入某一页。

```json
{"key":"new","scope":"preference","type":"bool","initial":true,"writer":"title"}
```

把上面的字段放入顶层 states 数组。在 titleNavigation 的 writes 数组中授权：

```json
{"button":"pavilion:mark","command":"read","state":"new","value":false}
```

按钮动作使用 `[{"submit":"read"}]`。目标只能是本包 writer 为 title 的 preference 或 session 字段，value 必须匹配已声明的标量类型。写入成功结果为 completed，可用 on.completed 接续。一次点击只允许一次提交。读档案计数与修改设置分别使用已有的公开查询和设置页；标题写入不能直接修改存档、货币或其他包的状态。

## 组合与退路

标题列按 titleStyle 定位，长标签会在帮助键旁留白。字号跟随内容时采用皮肤字号，玩家指定选项字号或行距后按实际字形换行，按钮背景和点击区一起增高；列表滚动不移动角落的返回按钮。滚轮、PageUp / PageDown 或键盘切换焦点可读后续项目。特别长的解释宜放入提示或文卷；标签原有 128 UTF-16 单元上限仍适用。尺寸变化时请松开后再按，避免旧位置提交。

- 主游戏先加载。样式取最后一份 titleStyle，菜单取最后一份 titleNavigation 或 titleMenu。两种菜单在同一包中互斥。旧 titleMenu 仍要求 start、load。
- 动态菜单需 1～64 页，每页 1～16 个键，routes、writes 各至多 256 项。每页按按钮全显示时核对布局，不能遮住右下角，尺寸限制见样式文档。首页 fallback 必须为 mods，子页必须为 back。即使全部按钮隐藏或锁定，右下角与 Esc 仍可退出。
- 模板、按钮、结果及剧情段在替换当前组合前检查。缺依赖、目标不存在、不可达分支、写入越权或布局越界时修正对应包。游戏返回标题后仍可操作菜单，已结束的剧情不会恢复。
