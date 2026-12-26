# 高级文本与动态模板 · ui.rich-text 1.0 / 1.1 / 1.2

1.2 增加[行内混排](#行内混排)：在同一句里分别设置人名、正文、引文和图标的外观，标题按钮、对白、剧情选项、提示和长文共用。

1.1 增加 [variants 动态叙述](encounters.md)：按条件、优先级和稳定键选择同一快照内的文字，不消耗随机数。原有片段继续使用 1.0。

一份模板可以给正文、短标签和提示使用。它由作者写好的片段构成。变量只填入文字，即使玩家名叫 `[b]南星[/b]$MALE$`，也不会变成粗体指令或再替换一次。样式由模板决定。普通对白仍走原插值与 BBCode；[F53 规则说明](rule-text.md)仍输出纯文本。

## 最小可用例

假定包 ID 是 `paper`。在本包 mod.json 的 capabilities 中加入：

```json
[
  {"id":"ui.rich-text","minVersion":"1.0"},
  {"id":"ui.conditions","minVersion":"1.0"}
]
```

在 data/conditions.json 中定义一个[共享条件](reading-conditions.md)：

```json
[{"id":"hasMoney","contexts":["game"],"when":"silver > 0"}]
```

在 data/reading-texts.json 中写：

```json
[
  {"id":"purse","contexts":["game"],"fallback":"查看钱袋",
   "parts":["钱袋：",{"if":"paper:hasMoney",
     "then":[{"value":"silver","format":"0","style":"positive"}," 两"],
     "else":[{"text":"空空如也","style":"warning"}]}]}
]
```

在 data/stories 下的 .story 文件中使用：

```text
# paper_visit
掌柜：@text(paper:purse)
return
```

`@text(包名:模板键)` 占完整对白正文。使用者和定义者各自必选 ui.rich-text 1.0。未启用的旧包按原样处理。仅静态定义不需要 ui.conditions；使用 if 或 value 的定义包还须必选 ui.conditions，按读取内容另行声明状态或常量能力。纯显示可用 saveImpact none。调用者引用其他包的模板、条件、状态或词条须直接依赖来源包。经 call、jump 进入其他包的段时按实际段归属检查。不要把引用放在变量、旧 BBCode、选择题题干或选项里期待二次解析。

## 一份模板如何编写

每项含本包唯一 id、非空 contexts、单行静态 fallback 和非空 parts 数组。id、词条类型和词条键使用英文字母、数字、连字符、下划线，点号分段。可写 locales 和 defines。未知字段、重名模板、冲突的词条标识、缺少必需引用、无效格式等会阻止启用，错误标出包和来源。同名不同包各自独立。

|片段|示例与含义|
|---|---|
|普通文字|`"请往"` 或 `{"text":"山门","style":"emphasis"}`。方括号和美元符按字面显示。|
|换行|`{"br":true}`。短标签把换行和制表符换成空格。|
|只读变量|`{"value":"input_text('guest')"}`、`{"value":"state_get('paper:pages')","format":"0"}`。只能写一个 [F62](reading-conditions.md) 读取项。不能执行命令、抽数或在此拼任意表达式。|
|可本地化的内插|`{"translate":"获得 {quantity} 件","languageKey":"reward.count","values":{"quantity":"input_number('count')"},"style":"emphasis"}`。本包须声明 `text.languages` 并提供同键默认文案。`values` 中每项只读且先编译，译文可以调换字段顺序并使用 `{quantity:plural|one=One item|other=# items}` 或数字格式；不能新增字段、条件、样式、动效、图标或链接。文本槽和安全边界不变。|
|数值格式|默认至多两位小数，`0`、`0.0`、`0.00` 固定小数位，`percent` 把 0.125 显示为 12.5%，`signed` 把 2 显示为 +2。只影响展示。布尔值默认 true / false，建议用条件选择本地化文字。|
|条件片段|`{"if":"paper:open","then":["进入"],"else":[]}`。两支都要写，可以嵌套。组合逻辑写在具名条件中。装配检查所有分支和译文，运行只选择命中的部分。先用 has_input 等保护可能缺少的值。|
|行内图标|`{"icon":"letter63/boat","text":"船","optional":true}`。使用 [media.index 的 texture 键](media-index.md)，由生效索引决定来源与备用图。必需图标要求索引项也为 required；可选项缺登记、缺图或载入失败时显示 text。纯文字宿主使用 text。|
|引用词条|`{"term":"paper:place:gate","text":"山门"}`。在 paper 的另一条模板上加 `"defines":"place:gate"` 作为说明。类型和稳定键由作者命名，显示文字可变。引用不会展开说明或调用脚本。可选引用加 optional:true，解析不到时只留文字。|

文字片段可选[文字动效与标点节奏](reading-motion.md)，由定义包必选 ui.text-motion 1.0。

有文字的对象片段可设置 style：normal、emphasis、positive、warning、muted。条件可以替换任意片段的文字和样式。强调与正向信息加粗，警示和词条带下划线，弱化用斜体，关闭颜色仍保留这些线索。避免只靠颜色表达成败。图标与词条的 text 是固定可读文字；可在不同分支使用不同文字。

## 行内混排

用到 `typography` 的定义包在 `mod.json` 中必选 `{"id":"ui.rich-text","minVersion":"1.2"}`。若指定字体，再必选 `ui.fonts` 1.0。下面沿用 [paper-fonts 字体包](fonts.md)的 `paper`，请将它加入直接依赖，或在本包声明这个 ID。只想立即试排时，可以把 `paper` 改成 `builtin.readable`。本例的包名是 `letter`，还须必选 `ui.text-motion` 和 `ui.inspection` 1.0。

`data/reading-texts.json`：

```json
[
  {"id":"quote","contexts":["title","game"],"fallback":"过了青石桥，便是回山的路。","parts":[
    {"term":"letter:person:teacher","text":"林教习","inspect":"both","delayMs":500,
     "typography":{"font":"paper","color":"#FFCE72","spacing":2}},
    " 道：“",
    {"text":"过了青石桥，便是回山的路。","motion":"fade",
     "typography":{"font":"builtin.readable","scale":1.4,"spacing":3,
       "color":"#96F3E0","gradient":"#F6BF73",
       "outline":{"width":2,"color":"#142735"},"shadow":{"x":4,"y":4,"color":"#784322"}}},
    "” ",
    {"icon":"letter/seal","text":"印","optional":true,"typography":{"scale":1.1}},
    {"text":"青苔","term":"letter:place:mountain","inspect":"click",
     "typography":{"font":"paper","size":37,"color":"#FF6753"}}
  ]},
  {"id":"teacher","defines":"person:teacher","contexts":["title","game"],"fallback":"教习","parts":["山中书院的习武教头。"]},
  {"id":"mountain","defines":"place:mountain","contexts":["title","game"],"fallback":"青苔山","parts":["江湾以北的一座山。"]}
]
```

对白可写 `：@text(letter:quote)`，按钮的 label 可指向 `letter:quote`。要显示印章图，在媒体索引登记 `letter/seal` 并提供图片，否则显示“印”。变量、翻译模板和词条的写法与普通文字相同，例如 `{"value":"input_text('guest')","typography":{"color":"#FFCE72"}}`。条件与 variants 写在外层，分别给各分支中的文字配置排版。

| 字段 | 范围与行为 |
|---|---|
| font | 稳定 ID，不填则继承。命中片段指定字体时即使正文字库也有字，仍用指定字体；缺字按它的备用顺序再到随包库。易读偏好可覆盖阅读区的选字，标题仍按作者设置。 |
| size / scale | 绝对字号 12～96 的整数，或当前控件字号的 0.5～2 倍。最多选一个；比例结果就近取整，半数向上，限制到 12～96。图标仅允许这两种尺寸，按正方形占位。大字阅读优先用比例。 |
| spacing | 额外字距 0～12 像素，空格也增加间距。换行和分页按排版结果计算。 |
| color / gradient | 均为 `#RRGGBB`。起色优先于 style 颜色；加终色后按该段字簇从头到尾过渡，单字用起色。未指定起色不能只写终色。 |
| outline / shadow | 描边指定 color 和整数 width（1～6）；阴影指定 color、整数 x 和 y（各 −6～6，不能同时为零）。正方向为右、下。给边缘留出装饰空间。 |

每段样式独立，不能写在换行或条件节点上。变量只插入字面内容。玩家暂时关闭动效时，静态排版仍可用。禁用按钮使用自身的禁用色，不绘制渐变或自定阴影。组合重音、连接符序列跨片段时，完整字簇沿用首字符的样式、链接和动效；图标单独占一位，回看记录替代文字。正文已经显示的部分随宽度和阅读设置重排，当前字幕保留原语言，回看不会重新求值。点击词条查看解释；关闭后点普通文字才执行外层动作。

外置译文只替换文字和允许的占位。启用 text.languages 的整组 locales 必须保留对应位置的 typography；建议译者使用 languageKey，避免重复配置。字体授权和补字范围见[字体指南](fonts.md)。同一行的多种中文字体以共同汉字校正墨迹位置，没有足够共同字时保留字体度量。设计极大字号或特殊字形后，仍要用最窄目标控件检查折行、装饰边缘和点查。

## 上下文、翻译及回退

- contexts 支持 title、game、history。模板引用的条件和词条说明须支持模板的全部上下文。标题不读取存档，回看只用当时传入的值。纯阅读不写状态。整份模板如需在标题和游戏共用，可以传入相同键的输入，或查询共同允许的全局值。
- locales 形如 `{"zh_Hant":["繁體正文"],"en":["Letter"]}`。每种语言给完整片段数组，最多 32 份，语言标签最长 35 字符。短横线和下划线等价，忽略大小写。按地区、父语言、默认 parts 逐级尝试，缺字、结果为空或过长继续回退。带 `languageKey` 的 `translate` 会从同一语言目录按稳定键取纯文本译文；只允许重排已经声明的值和改变展示格式。值以字面文本插入，不能执行 DSL、BBCode 或第二轮插值。
- 每项含各译文共最多 4096 个片段，条件最多 12 层。正文最多 16384 个 UTF-16 单位，沿用对白分页；短标签 128、单行；提示 2048、最多 12 个显式文本行。长度按图标替代文字计。超过容量时换完整候选，不截断姓名。控件宽度、折行和实际字体仍受宿主约束。
- 缺值、错型、条件求值失败、快照过期或上下文不匹配时整段使用 fallback（1–128 个 UTF-16 单位，单行）。界面收到诊断；不使用残余片段、上次的值或错误的 else。静态替代仍缺字时用破折号。建议作者准备短而不含敏感信息的替代文字。

## 宿主接入

```csharp
var frame = session.Conditions.Capture(ReadingContext.Title, inputs);
var binding = frame.BindText("ferryletter:invite");
var line = binding.Render(ReadingLayout.Label, "zh_CN");
```

同一次刷新中的条件和文本都用该 frame；数值变化后重新 Capture。ReadingLine.Runs 保留样式、图标和词条标识；PlainText 仅可作为文字输出。Godot 使用 ReadingTextView.Show 写入专用 RichTextLabel。内容分段调用 AddText / AddImage，绝不把 PlainText 作为 BBCode。对白可直接使用；[通用按钮](reading-buttons.md)和[悬浮、多层点查](reading-inspection.md)分别声明能力。启用 ui.inspection 后可配置 inspect、display、delayMs 和词条的 reveal 条件。作者标题菜单使用同一套按钮标签。
