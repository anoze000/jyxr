# 从空扩展写起：标题分支与渡口阅读

两份示例可以分别安装。只想学按钮就看「标题分支」，想做任务就看「渡口阅读与行动」。它们各自只依赖主游戏，不互相读取状态。下文用 `river` 代表主游戏 ID，请换成自己的 ID。使用支持 story.flow 1.2、ui.rich-text 1.1 和 story.encounters 1.0 的 JYXR 开发构建。本文给出两个最小包的写法，完整演练使用的内容包需自备。

## 完整演练（需自备示例包）

1. 在隔离的开发副本中，把需要的示例放在 mods/tidebook 或 mods/twinreed，确保 mod.json 直接位于该目录，旁边就是 data。选择对应主游戏，重新扫描，在社区模组勾选，应用。勿把两份 mod.json 合并。切换组合请回启动器，不要在同一盘游戏中途替换存档需要的包。
2. 开标题包后点「潮汐录」。有新卷时选「是」直读东岸，「否」进目录，取消回到原处。在目录中两枚「潮汐卷」分别打开东、西岸；鼠标停留可区分。点「标为已读」再返回，标题去掉「新」。只开渡口包时标题仍是启程、追忆、抚琴。
3. 用独立测试进度，在可操作的地图打开系统的调试控制台，执行下面第一行。首个可选「问船」对应东岸；第二页按 Esc 保留。买干粮，读完接信对白，回到可存档处。此时可以存档再读回。**不要先走动或推进时辰**。再单独执行第二行，点「打听今夜的消息」，选「渡河交信」。控制台要求主游戏允许调试，也可以从自制地图事件分别用 `story('reed_visit')`、`story('reed_finish')` 调用。示例没有给原版地图插入入口。

```text
run_story('reed_visit')
run_story('reed_finish')
```

以起始银两为零的独立测试为例：第一次会面得 8 两，买干粮付 3 两，剩 5 两。打听可领灯下 4 两或钟楼 2 两，最后为 9 两或 7 两。原有银两在此基础上另计。合卷放弃打听不会抽取。第一次见面还会加入两名船家并设置时辰，因此请用测试进度。两包均未启用时，主游戏没有这些新入口。

## 一、创建两个最小包

在两个空目录分别新建 UTF-8 文件。下面两份起点用于理解如何装配。进入完整示例时用对应目录的整份文件替换起点，不能把相同 ID 的两个版本同时装入。

**标题起点**：mods/tidebook/mod.json

```json
{"id":"tidebook","name":"标题分支","version":"1.0","type":"addon","dependencies":["river"],"saveImpact":"gameplay",
 "capabilities":[{"id":"ui.title","minVersion":"1.0"},{"id":"ui.buttons","minVersion":"1.0"},{"id":"ui.rich-text","minVersion":"1.0"}],
 "titleNavigation":{"root":"home","pages":[{"id":"home","buttons":["tidebook:start","tidebook:load"],"fallback":"mods"}]}}
```

data/reading-texts.json

```json
[{"id":"start","contexts":["title"],"fallback":"启程","parts":["启程"]},
 {"id":"load","contexts":["title"],"fallback":"追忆","parts":["追忆"]}]
```

data/reading-buttons.json

```json
[{"id":"start","contexts":["title"],"label":"tidebook:start","action":[{"return":"start"}]},
 {"id":"load","contexts":["title"],"label":"tidebook:load","action":[{"return":"load"}]}]
```

**渡口起点**：mods/twinreed/mod.json

```json
{"id":"twinreed","name":"渡口阅读与行动","version":"1.0","type":"addon","dependencies":["river"],"saveImpact":"gameplay",
 "capabilities":[{"id":"ui.rich-text","minVersion":"1.1"},{"id":"ui.conditions","minVersion":"1.0"}]}
```

data/reading-texts.json

```json
[{"id":"view","contexts":["game"],"fallback":"水面平静。","parts":["水面平静。"]}]
```

data/stories/crossing.story

```text
# reed_visit
旁白：@text(twinreed:view)
```

现在可以用同样的第一条控制台命令调出这句旁白。扩展到完整版时，先抄完整清单中的能力和状态，再按下面的文件关系加入定义，所有目标齐全后一起启用。示例中的 C# 只在项目验证时驱动输入，两个内容包都只需要 JSON 和 .story。

## 二、从标题按钮跟到实际去处

在 tidebook 中按这个顺序读：

1. mod.json 的 titleNavigation.root 指向 home。pages 列出完整按钮键，首页退路为 mods，子页是 back。菜单整体取加载顺序中最后一份；纯样式由 titleStyle 单独控制。原版无需额外按钮。
2. data/conditions.json 判定 public、open、new、one、two。data/reading-buttons.json 的 shelf 分别用 visible 决定出现、enabled 决定可按、hint 决定解释、label 决定题字、action 决定去处。锁定时立即解释，开放时悬停 400 毫秒。按 T 查提示，Shift+T 切换连续点查，Tab、Enter 继续查词，Esc 逐层退出。
3. data/reading-texts.json 的 shelf 控制卷数和强调。把 parts 里的「潮汐录」改成「江湖图谱」即可换字，保留稳定 id，并同时更新 fallback。提示中的「双苇渡」可以追到「听潮石」。将 hint 的 delayMs 改成 0 可立即显示。去掉 hint 即不显示这条帮助。
4. 改去处时让按钮 return 与 routes 的 id 对应。例如把确认 yes 的 east 换成 west 时应同步用 two 限制西岸可用。east、west 同为 document 动作，目标分别在 data/reading-documents.json 定义。标题允许 start、load、music、settings、mods、back、completed，以及声明过的 page、gallery、document、指定开局 start。标题提交只按 writes 授权写本包 writer 为 title 的偏好或会话值。普通文案不执行指令。

|数据来源|用途及寿命|
|---|---|
|tidebook:count|包给档案设初值 2，writer 为 rule。演示范围 0～2；0 锁定，1 卷已读后直达，多卷已读后进目录。真实项目须由自己的规则提供进度。|
|tidebook:secret、twinreed:east、twinreed:fair|包的 session 开关。分别用于保密、东岸是否开放和熟客价。联验模拟变化；同一会话换档仍保留。改 initial 后用全新会话演示。|
|tidebook:unread|preference 偏好，初始 true。点标记后变 false，停用再启用仍读取已保存值。调整档案和偏好初值时使用新测试档案，不会覆盖已保存值。|
|时辰、silver、名册、定向关系、待办轮次|由引擎保存和查询，游戏中可读。标题没有当前角色、任务或最近存档上下文。|
|reed_actor、reed_rain、rope、night1|剧情指定当前实例、天气、救人经历与见闻机会。天气是作者的布尔值；人物经历和抽取结果由引擎按实例、周目和槽管理。|

## 三、让渡口的文字和行动互相配合

|想改什么|从 twinreed/data 的哪个文件入手|
|---|---|
|同名船家、雨夜灯火|stories/crossing.story 的 reed_meet 加入同模板的 reed_east、reed_west；只给东岸记 rope。conditions.json 的 saved 按当前实例查经历，help 再核雨、时辰和交情。reading-texts.json 的 view 按 priority 降序取句，同级按 id 排，else 放通用句。先后看两位，回看保留各自的原话。|
|同名选项与快捷键|reading-buttons.json 的 fog、repair、east、west 对应隐藏、锁定、两个「问船」。普通分支写 @option；动态页在 story-options.json 通过结果名和原始键绑定。选项只 return selected，写入、转场交给剧情。键盘按可选顺序编号，不能拿显示编号当人物键。|
|预估、提示和实付|rule-tables.json 定义月饼配方；story-previews.json 的 buy 由 fair 切换 3/5 两。action 决定交易和耗时，show 只管公开什么。note 可用模板、短句或条件空值。listen 有实际耗时但无悬浮，back 不做交易。改价须重选；成功看 reed_order 和 _yield，再核「实际结算」。取消先查本次选择，不能重用上次收据。|
|卷内阅读和打听|reading-documents.json 的 note 可展开，reminder 只看公开任务。closed 合卷，news 出口才调用 reed_tell。encounters.json 中灯火和钟声同时可用时为 3:1。相同 night1 复用，只有 claimed 发钱。新的一次机会才使用新编号。|
|送信和期限|task-reminders.json 匹配任务、阶段、后继。task_wait 结束当前脚本及上层调用；下一次从 reed_finish 进入。选项的 slots 计路程，task_resume 处理交付。maps/bank.json 的地图路线再计一次地点操作。|

## 四、自己复查和迁移

- **A09**：用新测试档案分别设 secret=true、count=0、1、2。确认中改变资格时旧确认失效。访问待刊页，全锁仍能返回。两个同名按钮靠键区分。启停和顺序在启动器中改。
- **A11**：执行 `run_story('reed_pick')` 前先运行 `run_story('reed_meet')`。按 1，第三个原始选项被选中；下一页须松开重按。等待时由规则关闭 east，旧按键失效，焦点转给西岸。执行 `run_story('reed_register')`，End、上、Enter 可选无编号的第 12 页。
- **A13**：用 `run_story('reed_tea')` 悬停三个选项。让会话规则在按下和松开之间把 fair 从 true 切到 false，旧报价失效，短句消失，重新确认才付 5 两。用未发盘缠的独立空进度执行 `run_story('reed_checkout')` 验余额不足；Esc 取消不扣费。实时改价、丢焦点由配套联验模拟，不需要把修改状态的调试按钮公布给玩家。
- **A20**：用不同进度分别执行 `run_story('reed_send')` 或 `run_story('reed_strict')`，再执行 `run_story('reed_cross')`。亥到子一时辰，前者可到点交付，后者到点已迟。另开一轮接信后 `map('twinreed_bank','east')`，看西岸地点说明：抵达子时，叩门交付已是丑时。接信后执行 `run_story('reed_reissue')` 退信重接，旧轮次作废。
- **A22**：初次会面后用 reed_eastward、reed_view、reed_westward、reed_view 依次执行，比较「恩人」「客官」。改变字号或回看不重选旧句。reed_book 中先合卷再打听，重复打听不能再领钱。
- **A23**：分别只开一个、两个顺序都开、全部停用。只在独立坏包副本里给 dependencies 加入 absentbook，或把首页第三项改为 tidebook:ghostbutton。前者应提示缺依赖，后者提示未定义按钮；正在使用的组合仍可读西岸卷。修复后再应用。

迁入自己的项目时，给每个包分配唯一 id，同时改所有完整引用，给剧情段、结果变量、任务和表键加唯一前缀。原来的普通选项可逐个替换为 @option，旧剧情继续共存。旧标题菜单与 titleNavigation 二选一。自制主游戏还须替换船老大、主角、月饼、地图.大地图等内容引用。发布后保留存档已使用的实例、事件、任务、候选键。不要复制原版或历史样例的整个目录再一起启用。

常见装配错误：related 的三个参数必须都是固定文本键，不能把 story_text 传作目标。示例先比较说话人，再查固定东岸关系；npc_remembers 可以读当前实例。给条件加上 game 上下文并声明 rules.context。跨包引用要直接声明依赖。缺少出口时同时查文卷的 exits 和按钮返回值。

配套文档（源码 docs 目录）：title-navigation.md、reading-conditions.md、reading-text.md、story-options.md、option-preview.md、reading-documents.md、reading-history.md、task-reminders.md、npc-memories.md、encounters.md。
