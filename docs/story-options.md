# 剧情选项与动态菜单 · story.options 1.0

让玩家看到两个都叫“过河”的选项，按 1 走西岸、按 2 走东岸。要是西岸关门，东岸变成 1，剧情仍收到 east。菜单由写这段剧情的包显式启用；加载别的扩展不会给旧剧情加编号。

需要在选择前展示代价、风险或自定义悬浮说明时，可选用 [story.previews 1.0](option-preview.md)。

## 启用

在 mod.json 中必选 `story.options` 1.0，saveImpact 至少 gameplay。普通文字选项可直接用键盘。要用条件按钮，调用包和按钮定义包均必选 [ui.buttons](reading-buttons.md)、[ui.rich-text](reading-text.md)、[ui.inspection](reading-inspection.md) 1.0。引用条件的定义包另必选 [ui.conditions](reading-conditions.md) 1.0。跨包引用须直接依赖。动态菜单还要必选 [story.flow](game-dsl-v3.md#任务续接与交互结果) 1.0 或更高兼容版本。

## 普通选择

假设包名 pineford，data/reading-texts.json 有 game 文本 cross、why，data/conditions.json 有 game 条件 open。data/reading-buttons.json 例：

```json
[
  {"id":"west","contexts":["game"],"visible":"pineford:open",
   "label":"pineford:cross","action":[{"return":"selected"}]},
  {"id":"night","contexts":["game"],"enabled":false,
   "label":"pineford:cross","hint":{"text":"pineford:why","trigger":"both","delayMs":250},
   "action":[{"return":"selected"}]}
]
```

```text
船家：客官想往哪里去？
- @option(pineford:west)
  route = 'west'
- @option(pineford:night)
  route = 'night'
- 先不渡河
  route = 'leave'
```

只在原始选项行识别完整的 `@option(包名:按钮键)`。原有单项 if 和分支链进入菜单时各按原语义求值，筛掉的分支不会在刷新时补回。之后 visible、enabled、label、hint 用同一帧的游戏状态和剧情输入更新，支持条件嵌套。锁定不占数字键，可给原因配置悬停、点击或两者；可用项单击仍选中，查说明用 T 或点查模式。按钮动作只允许上例的 return selected。把询问、付费、跳转等写在剧情分支里，避免在选择等待中启动第二个请求。

至少留一个可走的分支。未提供取消的必选题在打开或刷新后没有可选项会明确报错。关闭西岸时，上例仍有“先不渡河”。

## 动态菜单

```text
flow_choose('bank','去哪边？',['west','night','east'],['西岸','夜渡','东岸'],15000)
if bank == 'selected' and bank_key == 'east'
  route = 'east'
```

可选的 data/story-options.json 按“结果变量名 → 稳定键 → 按钮”配置：

```json
{"bank":{"west":"pineford:west","night":"pineford:night"}}
```

列表可以动态生成，键与标签一一对应，键非空且唯一。相同包内复用结果变量名也会复用这份映射；不同菜单请用不同结果名。未映射的 east 使用给定文字。运行期标签、插值结果均按普通文本显示，不解释成按钮引用或富文本指令。此映射只供 flow_choose，表格多选和业务报价有自己的提交逻辑。

|返回|发生条件|bank_key|
|---|---|---|
|selected|确认当前合法项|原始键|
|cancelled|取消行、关闭或 Esc|空串|
|timeout|到达实际毫秒期限，0 不计时|空串|
|empty|传入空列表，不开窗口|空串|

非空列表即使业务项全锁或全隐藏也保留取消。换档或结束流程撤销旧请求，晚到的回复不能写入新档。

## 操作

- 数字区或小键盘 1～9 按当前可选顺序选择。取消不占号；超过 9 项可用上下、PageUp／PageDown、Home／End、滚轮或鼠标。Enter、数字区回车或空格确认，松开时提交。Tab 优先交给有词条的查看器，其余时候可用 Tab／Shift+Tab 移动。
- T 查看提示，Shift+T 切换连续点查。点查时鼠标、数字及确认不答题。Esc 先退出说明，再取消允许取消的菜单。持键重复和孤立松键不提交。
- 约每 100 毫秒及操作时刷新；原焦点仍可用则保留，消失时转向后一个可用项，末尾退至前一个。列表或可选性变化时旧手势作废。显示编号只供输入，作者始终按分支或键处理结果。
