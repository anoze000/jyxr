# 长文阅读页与局部刷新 · ui.documents 1.0

作者可以用同一套文卷做标题说明、书信、秘笈、问事页或可展开的案卷。普通对白仍由原来的剧情命令播放。下面用 folio 扩展举例。

## 先写一卷可阅读的信

文卷定义包在 mod.json 的 capabilities 中必选 ui.documents 和 [ui.rich-text](reading-text.md) 1.0。增添剧情的包还要必选 story.flow 1.0，saveImpact 至少 gameplay。只呈现标题说明的包可以使用 none。

在 data/reading-texts.json 放入以下模板：

```json
[
  {"id":"subject","contexts":["game","title"],"fallback":"书信","parts":["船家来信"]},
  {"id":"letter","contexts":["game","title"],"fallback":"信已送达。","parts":["明日渡口见。"]},
  {"id":"label","contexts":["game","title"],"fallback":"附记","parts":["背面的字"]},
  {"id":"note","contexts":["game","title"],"fallback":"旧堤","parts":["请从旧堤绕行。"]}
]
```

在 data/reading-documents.json 放入文卷：

```json
[{"id":"letter","contexts":["title","game"],"title":"folio:subject","blocks":[
  {"id":"body","kind":"paragraph","text":"folio:letter"},
  {"id":"ink","kind":"note","label":"folio:label","text":"folio:note"}
]}]
```

在[剧情](game-dsl-v3.md)中调用：

```text
# folio_letter
flow_document('folio:letter','letter_reply')
```

两个参数都是文本字面量。结果名须为可写的剧情变量，已有值须为文本。合卷后结果为 closed，剧情从下一句继续。打开期间占用当前剧情请求，不能保存、重进或同时再打开另一卷。切档、替换会话时原回复失效。

也可在[标题导航](title-navigation.md)的 routes 增加 `{"id":"read","action":"document","document":"folio:letter"}`，让相应标题按钮返回 read。路由所属包必选 ui.documents；标题只用 title 上下文，返回原菜单和按钮，不要求先载入存档。游戏命令所属包也须自行必选 ui.documents。跨包引用需直接依赖。

## 把调查做成同页交互

定义包必选 [ui.buttons](reading-buttons.md) 1.0。以下片段使用与上文相同的模板。放在 data/reading-buttons.json：

```json
[
  {"id":"ask","contexts":["game"],"label":"folio:label","action":[{"return":"heard"}]},
  {"id":"go","contexts":["game"],"label":"folio:note","action":[{"return":"river"}]}
]
```

向文卷数组追加一项：

```json
{"id":"case","contexts":["game"],"title":"folio:subject","exits":["river"],"blocks":[
  {"id":"letter","kind":"paragraph","text":"folio:letter"},
  {"id":"ask","kind":"action","button":"folio:ask"},
  {"id":"clue","kind":"quote","after":"heard","text":"folio:note"},
  {"id":"go","kind":"action","button":"folio:go"}
]}
```

```text
# folio_open
flow_document('folio:case','folio_result')
if folio_result == 'river'
  folio_path = 'river'
else
  folio_path = 'back'
```

- heard 只揭示本次打开中标有对应 after 的段落。重复打听不会重复插入。after 与 visible 同时填写时，两项都要满足。折叠、揭示和阅读位置随关卷清除。需要永久记住的线索，用专门出口让剧情记录，再用条件显示。
- river 是声明的出口，合卷后才交给剧情。只允许 game 独占的卷声明 exits，最多 64 个。closed 关闭，completed 留在原处，两者不能用作 after 或 exits。其他所有可达结果都要有对应的揭示或出口，反向也要匹配。出口不能兼作揭示。
- 内嵌按钮可条件分支、确认、展示、调用已声明的具名流程、返回结果。不能 submit，也不能让文卷直接扣费或发奖。询问取消或超时只结束此次操作；确认文案、条件或归属已变化的旧回复不能揭示线索。

## 段落和阅读操作

每包 1～256 卷，每卷 1～128 段。卷和段都要写 id，同卷段键唯一。引用模板、条件和按钮用完整键，须支持卷的全部上下文。文卷只接受 title、game 或两者共用。

|kind|必填内容（另有 id、kind）|显示方式|
|---|---|---|
|paragraph|text|普通正文|
|quote|text|引文框|
|image|image、text|media.index 的静态纹理键及图注；使用本包或直接依赖的索引，保留文字说明|
|note|label、text|初始折叠，展开才绑定正文|
|reminder|reminder|仅 game，必选 [ui.task-reminders](task-reminders.md)，填写待办完整键。随任务阶段、期限和公开条件局部刷新。|
|action|button|同一卷内按钮键唯一；显示、可用和提示由按钮自身控制，提示需 ui.inspection|

正文类段落可加 visible（布尔值、条件键或按钮同款分支，需要动态判断时声明 ui.conditions）和 after。模板沿用词条、译文、变量与阅读设置。页面按可见性及所依赖的值更新，未变化的正文保留；阅读偏好或语言改变时整体重排。页面上方增减内容时按首个可见段与偏移恢复位置，受滚动边界限制。

滚轮、Page Up / Page Down、Home / End 阅读。Esc 优先退出词条或取消确认，再按可合卷。游戏内如启用 [ui.reading-history](reading-history.md)，可以打开已有回看；浏览案卷本身不生成剧情收据。
