# 通用按钮、条件动作与提交 · ui.buttons 1.0

一个按钮用一个稳定键标识。比如“问路”可以在还没发现码头时隐藏，看到码头后变灰，船家到岸才可用。新消息可以改变标签；是否询问近路可以独立改变，显示“问路”的另一个按钮也可以直接打开地图。

在声明按钮或流程的包中必选 ui.buttons 1.0 和 [ui.rich-text 1.0](reading-text.md)。引用条件的包还须必选 [ui.conditions 1.0](reading-conditions.md)。纯交互声明可以使用 saveImpact none。涉及写入的业务能力另由实际承办的宿主检查。没有声明该能力的旧包继续使用原菜单。

## 数据示例

假设模组 ID 为 ferryguide，以下为 data/reading-buttons.json 的完整例子。条件及文本键均使用 `包名:键`。在同包 data/conditions.json 中定义 seen、open、new、direct，在 data/reading-texts.json 中定义 route、news、wait、ask、short、long。每条定义都要覆盖调用方的 contexts。

```json
[
  {
    "id":"guide","contexts":["title","game"],
    "visible":"ferryguide:seen","enabled":"ferryguide:open",
    "label":{"if":"ferryguide:new","then":"ferryguide:news","else":"ferryguide:route"},
    "hint":{"if":"ferryguide:open",
      "then":{"text":"ferryguide:route","trigger":"hover","delayMs":800},
      "else":{"text":"ferryguide:wait","trigger":"both","delayMs":0}},
    "action":[
      {"if":"ferryguide:direct","then":[{"return":"direct"}],
       "else":[{"ask":"ferryguide:ask","timeoutMs":15000,
         "yes":[{"call":"ferryguide:path","on":{"north":[{"return":"bridge"}]}}],
         "no":[{"show":"ferryguide:long"},{"return":"road"}]}]}
    ]
  },
  {"id":"path","contexts":["title","game"],"flow":[
    {"if":"ferryguide:open","then":[{"show":"ferryguide:short"},{"return":"north"}],
     "else":[{"return":"closed"}]}
  ]},
  {"id":"map","contexts":["title","game"],"label":"ferryguide:route","action":[{"return":"map"}]}
]
```

数组可以混排按钮和具名流程。id 在本包两类中不能重名，用英文字母、数字、下划线和连字符，点号分段。contexts 为 title、game 或两者；history 只能回看。跨包引用须直接依赖来源包。装配会检查所有分支，包括实际不会选中的分支。名称、颜色、显示顺序和翻译均不能代替稳定键。

|控制项|规则|
|---|---|
|visible|默认 true。布尔值、完整条件键或嵌套 if/then/else。为假时整行隐藏，不参与焦点和快捷键。|
|enabled|默认 true。写法同 visible。锁定会停用主动作，保留作者允许的说明入口。|
|label|必填。引用 F63 文本键或按条件选键。改变一小段时可直接在同一模板里分支。|
|hint|省略或 null 表示无提示。按条件选择提示对象或 null。text 引用 F63 文本，trigger 为 hover、click、both，默认 hover。delayMs 默认 500，0 表示立即；display 为 bubble 或 panel。点击说明有独立按钮；本包必选 [ui.inspection](reading-inspection.md) 后，页面查看器可使用延时、固定和多层说明。|
|action|必填非空动作数组。执行顺序按数组。|

各项的条件选择都用 `{"if":"包名:条件","then":…,"else":…}`，可以继续嵌套。多条件、计算、变量和有序 elif 可直接写在 F62 具名条件里。布尔读取出错时禁用该次交互并保留诊断。标签和提示由 F63 渲染，不把文案当动作解析。

## 点击后能做什么

|动作|结果|
|---|---|
|if、then、else|选择一个动作数组。两支都必须写。|
|ask、yes、no|ask 为确认模板键。同意走 yes，明确拒绝走 no，关闭或取消直接停止。timeoutMs 省略或为 0 表示不计时；正数到期终止。两个毫秒字段范围都是 0–600000。|
|show|显示一段文本，关闭取消，明确继续才走下一步。|
|call|调用已声明的具名 flow，支持跨包引用和结果表 on。禁止递归。|
|return|返回稳定结果键，结束当前按钮或被调用的流程。结果是给调用方的数据，不会直接执行同名脚本。|
|submit|仅使用宿主为该按钮、该上下文明示授权的本地业务键。如 `{"submit":"reserve","on":{"applied":[{"return":"booked"}],"denied":[{"return":"unavailable"}]}}`。宿主必须已允许来源包的 reserve，不能传入任意脚本、函数名或路径。|

call 和 submit 都可用 on 按返回键选择动作数组，未配置对应分支时，completed 继续，其他结果原样返回。没有 return 的普通流程结束时返回 completed。一个输入只允许一次正式提交，提交后只应展示结果并返回。已交付的收据不会因关闭反馈框而退款或重复交付。业务拒绝由收据的 Accepted=false 标识，不能根据一段成功文案判断实际支付。每项最多 256 个节点，嵌套及具名调用各最多 12 层；一次执行最多 512 步。超限、中断、失效及超时都有独立退路。

## 给界面开发者

1. 页面打开时用当前 GameSession、ReadingContext、允许的稳定键列表、只读报价提供者、询问与展示控件创建 ReadingButtonPage。按页面、按钮、上下文、动作键绑定 ButtonCommand；页面初始化会遍历全部分支检查权限。[动态标题](title-navigation.md)已接内建操作、子菜单与授权提交；剧情选项见 F67 排期。
2. 每次刷新用 ButtonInputs 一起提供授权公开的变量和 ButtonOffer。Target 要使用实例或业务标识；Revision 覆盖目标和业务版本；Price 和 Parameters 记录金额与关键参数，不以显示文案推断。报价及输入须同源；任何足以改变购买内容的变化都要更新报价或修订号。原地先改后还原时也要递增版本。
3. Godot 使用 ReadingButtonView 将一行、主按钮、富文本标签及可选的独立帮助按钮绑定到页面。如需要可点击提示，应提供帮助按钮。启用点查的页面传入同一个 inspector；其他页面自行接 HelpRequested。使用 ReadingButtonPrompts 的三项回答控件。页面负责布局，业务数据、偏好和语言改变时调用 Refresh。页面离开、切换或销毁时 Dispose 页面和绑定；每次打开都要创建新页面。
4. 非 Godot 调用方保存 Refresh 返回的状态，按下时 Press，取消手势用 CancelPress，释放用 ReleaseAsync。一个输入不能复用，等待期间不允许新操作或存档。使用 F05 请求票据，读档、切包和页面过期会撤销旧请求。资格、目标、版本、参数、费用或动作分支变化时必须重新选择。确认文字缺必要值时停止操作。
5. 处理 ButtonOutcome 的 Status 和 Result，区别正常返回、拒付、取消、超时、忙碌、失效、锁定和离开。宿主的同步提交须在会话线程内再次核对权威报价，原子写入并返回 ButtonReceipt。跳转或后续剧情放在请求结束后由页面接续；不要在持有票据时重入剧情。已离开页面可返回 Leave=true，旧序列随即终止。
