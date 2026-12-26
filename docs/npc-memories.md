# NPC 经历与记忆 · story.memories 1.0

玩家在渡口救了东岸的船家。此后他称玩家为“恩人”，愿意带玩家抄近路。西岸的船家和他同名，使用同一份人物定义，却从来没有经历过这件事。两个人的经历可以独立改变。

## 选保留范围

把下面字段放进本包 mod.json，`river` 换成主游戏 ID。调用包及定义包都须必选 story.memories，saveImpact 至少 gameplay。只在剧情里使用时，仅需这项能力。下例还使用了[通用条件](reading-conditions.md)和[高级文本](reading-text.md)。

```json
{
  "id":"ferryfolk","name":"渡口故人","version":"1.0","type":"addon",
  "dependencies":["river"],"saveImpact":"gameplay",
  "capabilities":[
    {"id":"story.memories","minVersion":"1.0"},
    {"id":"ui.conditions","minVersion":"1.0"},
    {"id":"ui.rich-text","minVersion":"1.0"}
  ],
  "npcMemories":[
    {"key":"rescued"},
    {"key":"promise","scope":"save","actors":[
      {"identity":"east.boatman","instance":"ferry_east","character":"船老大"}
    ]},
    {"key":"teacher","scope":"profile","actors":[
      {"identity":"east.boatman","instance":"ferry_east","character":"船老大"}
    ]}
  ]
}
```

|scope|适合的经历|读旧槽|重开该周或下一周|另开新游戏|
|---|---|---|---|---|
|round（省略时默认）|本周救过谁、谁见过密信|按槽恢复|清除|清除|
|save|同一进度延续到下一周的约定|按槽恢复|保留|清除|
|profile|同一主游戏所有槽共享的传承|沿用当前档案，不受旧槽影响|保留|保留|

- round 的归属在写入时由实例键确定，省略 actors。可用同一事件键记录多名人物。只认正式队员、随从、后备和暂离组中的实例，不从显示名、队列位置、好感或战斗临时角色推算。
- save、profile 必填非空 actors。每人声明一个持久身份 identity、固定实例键 instance 以及对应人物定义 character。同一包内身份与实例一一对应，跨事件复用要保持三者一致。人物尚未登记时查不到；重遇时三个键必须匹配。为剧情中的另一人分配新的实例键，即使他长相、名字和人物模板都一样。
- 事件键、身份用英文字母、数字、下划线、短横线，允许点号分段；事件不可与本包 states 同名。跨包查询须直接依赖事件所属包。写入和遗忘限本包，事件键必须是完整的固定文本。角色参数可取剧情变量。

## 在剧情中记入、询问和遗忘

```text
# ferry_meet
join('ferry_east','船老大')
join('ferry_west','船老大')
ferry_speaker = 'ferry_east'

# ferry_rescue
npc_remember('ferryfolk:rescued',ferry_speaker)

# ferry_ask
船家：@text(ferryfolk:greeting)
if condition('ferryfolk:grateful')
  ferry_route = 'shoal'
else
  ferry_route = 'wait'

# ferry_release
npc_forget('ferryfolk:rescued',ferry_speaker)
```

将记入语句放在玩家确定行动且救援成功的分支内。可用 `npc_remembers('ferryfolk:rescued',ferry_speaker)` 直接判断。重复记入只有一份；重复遗忘无额外变化。遗忘后可以再次记入。若救援同时发奖，奖品的防重复领取仍需独立凭据。查询不存在的实例返回假，写入不存在或未获授权的实例会报错并撤回这次执行。

data/conditions.json：

```json
[
  {"id":"grateful","contexts":["game"],
   "when":"npc_remembers('ferryfolk:rescued',story_text('ferry_speaker'))"}
]
```

data/reading-texts.json：

```json
[
  {"id":"greeting","contexts":["game"],"fallback":"客官，过河吗？","parts":[
    {"if":"ferryfolk:grateful",
     "then":[{"text":"恩人","style":"positive"},"，请随我走浅滩。"],
     "else":["客官，水急，还是等明早的船吧。"]}
  ]}
]
```

界面用 game 上下文，可以填固定实例键、story_text 或 input_text。未传入可选值时先用 has_var 或 has_input 守卫。标题和回看不查活跃名册；回看展示当时公开的话。预览和刷新不写记忆、不耗时、不抽随机。剧情仍可用同一个条件决定实际路线、关系或任务分支。

## 保存与撤销

离队转入后备仍是原人。槽内经历沿用执行检查点；档案经历在本段即可查询，最外层成功才提交。中断、异常、换槽和联合付款失败不把暂存经历带入新状态。停用扩展时，能正常载入的存档和档案会保留未启用的经历数据，重启该扩展时按当前声明校验。其他内容依赖和存档兼容规则照常适用；改掉保留范围或更换持久身份不会自动迁移旧记录。发布后请保留原绑定，为不同含义使用新键。
