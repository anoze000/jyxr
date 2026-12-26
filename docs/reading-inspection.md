# 悬浮、连续点查与多层说明 · ui.inspection 1.0

假设读者在对白中看到“青石桥”。悬停会浮出一段说明，里面的“守桥人”还能继续点开，再查“引路诀”。从引路诀点回青石桥时回到第一层。仅当作者提供公开说明时才可查，文字、输入值和物品名均不会自动生成链接。

## 最小示例

内容包 ID 为 pine。在 mod.json 的 capabilities 中必选 `ui.rich-text` 和 `ui.inspection`，minVersion 均为 `1.0`。静态说明不写存档，允许 saveImpact 为 none。放入 data/reading-texts.json：

```json
[
  {"id":"start","contexts":["game"],"fallback":"过桥","parts":[
    "沿路走到",{"text":"青石桥","term":"pine:place:bridge"},"。"]},
  {"id":"bridgeNote","defines":"place:bridge","contexts":["game"],"fallback":"石桥","parts":[
    {"text":"守桥人","term":"pine:person:guard","delayMs":0},"住在北岸。"]},
  {"id":"guardNote","defines":"person:guard","contexts":["game"],"fallback":"守桥人","parts":[
    "他每天清晨都会巡查",{"text":"青石桥","term":"pine:place:bridge","inspect":"click"},"。"]}
]
```

在本包故事中写一行 `行人：@text(pine:start)`。普通对白如需对照，直接写 `行人：沿路走到青石桥。`。只有第一行提供点查。模板语法、locale、上下文和图标见[高级文本](reading-text.md)。

|声明|作用|
|---|---|
|defines、term|定义用 类型:键，引用用 包:类型:键。可描述人物、装备、物品、天赋、武学、状态、地名、任务或新概念。类型是命名空间；引用对象由声明确定，不按字面搜索。跨包要有直接依赖；上下文必须覆盖引用者。|
|inspect|写在 term 片段上。启用后缺省 both，支持悬停和手动。click 仅手动；off 只留文字。未启用 ui.inspection 的旧引用保持原有文字标记，不能写新字段。只对本包必选声明生效。|
|delayMs|只用于 both，0～600000 整数毫秒，默认 500；0 在下一绘制帧显示。换词重计，轻移不重计。|
|display|bubble 默认小气泡；panel 用于长说明。两者都允许阅读子词条和滚动。|
|optional|true 且找不到可用定义时只留原词；缺必需引用会阻止启用。|
|reveal|写在含 defines 的模板上，例如 `"reveal":"pine:known"`。必选 [ui.conditions](reading-conditions.md) 并定义相应条件。条件为假或无法读取时，引用只留原词。受限说明禁止从替代文字、子层或深度摘要绕过。若原词也不能透露，用 if 控制整个片段。|

## 操作

- 鼠标停在词上可预览。移入说明有 240 毫秒过渡，离开时收起未固定层。点击词条或按 T 固定；同一目标再按 T 或点击“解锁”解除。Tab / Shift+Tab 轮选当前层可查词，Enter 或空格查看；方向键上、下与翻页键滚动。输入框编辑时保留文字输入。
- Shift+T 或页面“点查”入口进入连续点查，指针旁显示问号。单击已绑定目标只查看说明，空处给出“暂无公开说明”。Esc 先逐层返回，最后退出模式。再次 Shift+T 一次退出。退出后的下一次独立操作才可提交。
- 子层可以引用祖先，手动查看时直接回到已有层。最多同时展开 6 层，再查时只给已获准的摘要。空间不足时显示单窗与路径，返回保留父层阅读位置。单个说明采用提示版式，最多 2048 个 UTF-16 单位、12 个显式文本行；更长正文应分段。
- [按钮](reading-buttons.md)另声明 ui.buttons。本体可点击时正常执行操作，说明走独立帮助入口；锁定时可选 hover、click 或 both，hover 单独使用时不响应普通主按钮点击。长按或按下过程中切入点查会撤销该次提交。没有说明的按钮也受点查模式拦截。

## 页面接入

同一页面只建立一个 ReadingInspectorView。控件在树上时用 Attach(page, current) 绑定页面有效期；传给 ReadingButtonView 的 inspector 参数。批量创建按钮时由 ReadingButtonPage.SupportsInspection 判断是否有启用者。控件的显隐、对象、标签或提示声明改变后刷新按钮。交易实例用 ButtonOffer.Target 表示，不能用行号或重名标签代替。独立说明控件和主按钮共享本人本次报价，查看不取得提交票据。

高级文本用 ReadingTextView.Show 得到 ReadingLine，再用 BindText 传入同一标签、结果、只读绑定及当前页可见范围。只给可查片段附加本地片段序号。对白每页更新范围，自动翻页与按住跳过在阅读时让位。其他页可用 BindControl 传入只读说明来源和实例，换页、退场或销毁时 Detach。页面若自行轮询输入或处理长按，应在 State.Continuous 时拒绝业务动作；查看不改业务时钟。[阅读偏好](reading-preferences.md)控制自动悬浮、延时和两组按键；手动限定和关闭优先。上文 T、Shift+T 为默认值。

[信息面板](info-panels.md)在行所属包也必选 ui.inspection 时复用公开 detail，没有 detail 用行文本。支持普通物品、合栈或单件装备、武学、人物天赋等。按原始行身份和实例来源跟随数值，重复或已移除的来源关闭。另见[任务提醒](task-reminders.md)和[战斗读数](battle-feedback.md)。这些动态读数只打开一层，名称与描述按纯文字处理；多层说明用上面的 term 和 defines 显式关联。

实况按页面来源重读；对白局部输入保持当次内容，回看只取原快照。说明按父到子复核，缺少授权或换档、会话退役时停止显示。不会加载代码、调用剧情或产生随机抽取。
