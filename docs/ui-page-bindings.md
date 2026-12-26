# 页面 1.1：数据绑定、条件交互与高级控件边界

[1.0 布局、坐标和资源](ui-pages.md) · [页面](../tools/ThemeCheck/Examples/bindings/ui-pages.json) · [条件](../tools/ThemeCheck/Examples/bindings/conditions.json) · [高级文本](../tools/ThemeCheck/Examples/bindings/reading-texts.json)

## 从商品页开始

示例包 ID 为 `folio99`。将上面三份 JSON 放入包的 data 目录，**只取页面数组第二项**即可独立使用商店；前两项合用可再换背包。改包名要同时改引用前缀。第三项人物画布还需 1.0 指南所述的 paper 和 seal 图片、媒体索引、主题资源及对应必选能力。把以下条目放在 mod.json 的 capabilities 数组中，启用包后用 `-- --ui-pages=atlas` 在策略许可时临时选页。未指定按[主题策略与偏好](theme-selection.md)选择。可直接生成的背包与人物双页扩展示例见[汀月行舟](theme-authoring.md)，其中的资源键独立于上方片段。

```json
[
  {"id":"ui.pages","minVersion":"1.1"},
  {"id":"ui.conditions","minVersion":"1.0"},
  {"id":"ui.rich-text","minVersion":"1.0"},
  {"id":"ui.buttons","minVersion":"1.0"},
  {"id":"ui.inspection","minVersion":"1.0"}
]
```

仍用 1.0 的页面不必改。下列新增内容要求文件内该页 version 为 1.1、包必选 ui.pages 1.1。bind 要求 ui.conditions 和 ui.rich-text，绑定按钮再要求 ui.buttons，hint 需要 ui.inspection。直接引用使用 包名:键，跨包声明直接依赖，上下文为 game。详见[条件](reading-conditions.md)、[高级文本](reading-text.md)、[按钮](reading-buttons.md)和[点查](reading-inspection.md)。

```json
{
  "kind":"button","action":"open",
  "bind":{
    "visible":"folio99:selected",
    "enabled":{"if":"folio99:selected","then":"folio99:ready","else":false},
    "label":"folio99:review",
    "reason":"folio99:locked",
    "hint":{"if":"folio99:ready",
      "then":{"text":"folio99:hint","delayMs":180},
      "else":{"text":"folio99:why","trigger":"both","delayMs":0}}
  }
}
```

选中商品时显示。可购买时写「查看详情」，悬停 180 毫秒出现说明；不可购买时置灰并写「暂不可购买」，悬停或单击读原因。作者也可省略 enabled，让玩家始终能查看有货品的原生详情，由详情决定购买按钮是否可用。即使开启快捷购买，这个页面入口仍需在原生详情确认报价。

## 公开数据与操作

|页面|input_text|input_number|input_bool|业务动作|
|---|---|---|---|---|
|inventory 背包|title、selected|count、quantity|hasSelection|open 查看选中实例，使用/装备另走原流程|
|shop 购买|title、selected|count|hasSelection、canBuy|open 查看选中商品，发货与扣款归商店服务|
|roster 队伍人物|name|level、hp、mp、attack、defence|无|previous、next 切人，equipment、skills 到原生页签|

- 例：条件 `input_number('count') > 0`，文本片段 `{"value":"input_text('selected')"}`。count 为当前列表条目数，quantity 为所选堆数或 1，空选中为 0、selected 为空串。hasSelection 表示有有效选择；has_input 只表示该字段存在。canBuy 是与原商店相同的余额和限购初筛，不承诺最终成交。人物 hp、mp 为队伍页显示的上限，攻防是原面板估算值。xp 仍用静态 text.field 展示进度。
- 装配检查所有分支、语言、引用条件、词条及其揭示条件。只读表内正确类型的输入和 is_game。不存在的键、原始故事变量、私有状态、隐藏费用、has_input 探测未知字段、未经声明的样式/预览读数都拒绝。价格不进入模板。需要询价时打开原生详情。模板值只作文字，不解析变量中的富文本标记。样式能感知控件状态，不能读取业务对象。
- shop 需一个 collection 及 open。text.field 支持 title、count、selected，不支持 detail 或 portrait；仅列出商店实际开放的商品。出售、回购、标签、货币选择等使用 native 回到原界面。

## 表达与提交顺序

1. 流式 `{"kind":"rich","bind":{"visible":"folio99:ready","label":"folio99:note"}}` 是动态正文或标题。label 必填。业务 button 的 bind 可选，支持 visible、enabled、label、reason、hint、action。固定 back 和 native 都必须保留且不可绑定。1.1 每个流式 action 入口唯一，手绘 hotspot 共享对应按钮的可见性、可用性和最终动作；不能另写绑定。
2. visible、enabled 默认 true，可写布尔值、条件键或嵌套 if/then/else。文字与动作也能用相同分支，叶子分别用文本键和本页业务动作名。比如 `"action":{"if":"folio99:alive","then":"skills","else":"equipment"}` 放在 bind 内。外层 action 仍是热区引用的入口名。省略 label 就按实际动作命名；禁用时 reason 覆盖它。hint 叶子可为 null 或 text、trigger（hover / both，后者允许单击已禁用按钮）、delayMs（默认 500，0～600000）、display（bubble / panel）。可用按钮的单击执行动作。提示和行内词条沿用阅读偏好。
3. 换人、换条目、列表刷新或余额变动时重取相关公开值。隐藏项退出焦点链，变更时撤回旧提示。求值异常关闭该入口，原生出口仍在。重排、换语言、换主题、离页、换档等使原按压或确认失效。选回同名对象、余额改回原数也不会接续旧交易。详情复核访问、对象、价格、库存、支付状态与会话，只接受一次。页面树、选择、焦点、提示与确认回调均不进入存档。

## B 与 C 支持表

|请求|本版结果|
|---|---|
|B 画布、坐标、图层、文字、热区、滚动和键盘替代操作|可独立交付；示例人物页可换人、看攻防、进入装备或武学|
|B 普通绑定、模板与原生业务入口|限上表三页，原生业务负责最终资格与写入|
|C 专用控件（包括 meridian.drag）|本版没有外部控件执行器。只支持在布局流中申请，缺失时校验并使用显式 fallback，产生带节点位置的警告；无退路则拒绝该次装配|
|任意脚本、DLL、调用引擎方法、直接改存档|无此入口，沿用 F60 的边界|

例：`"meridian":{"kind":"widget","capability":"meridian.drag","fallback":"stats"}`。把 meridian 放入 children，另定义 stats 为一棵普通属性栏子树。退路占用原位置、沿用深度与唯一挂载限制，必须提供可达的操作。widget 自身不能再挂脚本、参数或额外子节点。示例的 stats 确实渲染；拖动经脉玩法仍需开发。

**评估一个可拖动经脉图时的接入约定（未来）**：先明确控件能力版本、页面和焦点归属。业务仅发布允许看见的点、连接、名称、可用态和目标标识；未发现的路径、隐藏消耗不下发。按下取得当前选择和修订，移动只更新本地连线；松开请求业务核验起点、终点和资格，经原生报价确认后才改变角色。键盘可先选起点再选终点。失焦、取消、换人、主题重建、读档、离页取消捕获，释放图像、提示和订阅，迟到结果作废。缺控件或无法拖动时用已声明的列表/按钮；若没有等价业务操作，明确只读或拒绝，不宣称可用。预览只提供模拟公开值，禁用写入。满足这些条件后再单独评估是否值得引入引擎内控件。
