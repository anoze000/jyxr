# 动态叙述与事件候选池

同一处渡口，白天写「河面浮着一层薄雾」，雨夜写「雨点落在空船上」，如果船家曾获救且双方有交情，再写「浅滩亮起一盏灯」。作者可以让玩家反复看这段话。只有玩家选择打听消息，剧情才抽取一次见闻。

## 1. 决定眼下显示哪句话

定义变体的包必选 ui.rich-text 1.1、ui.conditions 1.0。仅做文本可以使用 saveImpact none。时间来自游戏时钟，天气由内容包提供；下面用剧情变量 bank_rain，作者也可换成已声明的状态。查询关系另需 rules.context 1.0；查询经历需 [story.memories 1.0](npc-memories.md)，这两项和见闻池要求 saveImpact 至少 gameplay。

data/conditions.json：

```json
[
  {"id":"wet","contexts":["game"],"when":"has_var('bank_rain') and story_bool('bank_rain')"},
  {"id":"night","contexts":["game"],"when":"current_time_slot in ['亥','子','丑']"},
  {"id":"friend","contexts":["game"],"when":"condition('rainbank:wet') and condition('rainbank:night') and related('主角','friend','bank_guide') and npc_remembers('rainbank:rope','bank_guide')"}
]
```

related 按源实例、关系类型、目标实例检查方向。示例的船家按 bank_guide 实例登记，在获救后由剧情建立关系、写入 rope 经历。该经历要先在本包 npcMemories 声明。

data/reading-texts.json：

```json
[
  {"id":"bank","contexts":["game"],"fallback":"渡口静悄悄。","parts":[
    {"variants":[
      {"id":"wet","priority":5,"when":"rainbank:wet","parts":["雨点落在空船上。"]},
      {"id":"night","priority":1,"when":"rainbank:night","parts":["水上只剩一弯月。"]},
      {"id":"friend","priority":10,"when":"rainbank:friend","parts":["雨幕深处，",{"text":"浅滩","style":"emphasis"},"亮起一盏灯。"]}
    ],"else":["河面浮着一层薄雾。"]}
  ]}
]
```

在剧情中使用整句 `旁白：@text(rainbank:bank)`。variants 可以作为[高级文本](reading-text.md)的一段，内部可放其他片段、样式、词条和动态值。每组 1～64 项，各自有稳定 id，priority 缺省 0，按从大到小判断，同级按 id 的 Ordinal 升序，取首个命中。改数组排列不会改变并列结果。else 必填，表示所有合法条件都为假；表达式缺值或求值出错会走整条模板的 fallback，并产生诊断。组内各分支和译文都要通过装配校验。

一次展示使用同一份条件快照。重排、重复渲染、查看词条不重新决定原句，回看保留已公开文字。新的展示才按当时环境选句。这里不使用随机数，也不建立见闻记录。

## 2. 玩家确认打听后，抽一次见闻

在 mod.json 的 capabilities 中必选 `{"id":"story.encounters","minVersion":"1.0"}`。池可以独立使用；带 when 的池还需 ui.conditions。使用引擎已有抽样器，无须为了抽见闻另开旧命令 sample_pool。

data/encounters.json：

```json
[
  {"id":"rumor","fallback":"quiet","candidates":[
    {"id":"lamp","when":"rainbank:friend","weight":3,"cooldownSlots":2,"limit":2},
    {"id":"bell","weight":1,"noRepeat":true},
    {"id":"flood","weight":0}
  ]}
]
```

池键、候选键和回退键是作者定义的稳定标识，最长 128 个字符，使用英文字母、数字、下划线、短横线及分段点号。每包 1～256 个池，每池 0～256 个候选。所有候选键及回退键在池内唯一。它们只代表结果，发奖、调用剧情或开放路线由作者按结果分支。

|字段|规则|
|---|---|
|when|可省略。引用支持 game 的[条件](reading-conditions.md)，跨包需直接依赖。|
|weight|必填非负整数，总和不超过 2147483647。权重零不参选。|
|cooldownSlots|缺省 0。按游戏时辰差计算，自选中开始计时，恰好到点即可再选，跨日照算。|
|limit|不填则不限，否则为正整数。每个池、每个候选分别计本周目选中次数。|
|noRepeat|缺省 false。为 true 的候选若是上一次实际选中的条目，本次不可选。空池回退不会解除限制。|

首次正式调用先排除零权重、次数用完、冷却中及禁止连出的条目，再在同一份 game 快照中核条件。两项都合格时 lamp 和 bell 的权重比为 3:1；多个有效项按声明顺序分配整数区间，消耗一次抽样。只剩一项直接取用。无候选或全为零时采用 fallback，既不抽样也不改变上一次实际选中项。条件报错会中止，不放宽资格。

## 3. 分开保存“听到的事”和“领过的东西”

```text
# bank_start
bank_visit = 'first'

# bank_ask
船家：要听听今晚的消息吗？
- 打听
  encounter_pick('rainbank:rumor',bank_visit,'bank_news')
- 先告辞
  bank_left = true

# bank_collect
encounter_claim('rainbank:rumor',bank_visit,'bank_pay')
if bank_pay == 'claimed'
  if bank_pay_key == 'lamp'
    change_silver(7)
  elif bank_pay_key == 'bell'
    change_silver(3)
```

- 池用固定的完整键。第二项是作者给这一次机会的编号，可以是固定文本或保存编号的文本变量。使用 1～128 个字符，不含控制字符、首尾空白。到下次真实机会才改为 'second' 等新编号；不要每次打开界面就换号。不同池可以独立使用相同编号。
- 第三项是固定的结果变量名。预留该变量和同名加 _key 的文本变量，避免与触发编号共用。成功弹出选项、预览或悬停都不应调用写命令，把它们放在确认后的分支。
- encounter_pick 写入 picked（首选）、fallback（首次空池）或 replayed（已有记录），另把实际候选键或回退键写入 bank_news_key。重复调用沿用旧结果，即使天气和资格已变。用结果键决定展示，不用它直接反复发奖。
- encounter_claim 同一编号仅第一次实际领取返回 claimed；重复为 closed，回退为 fallback，尚未抽过为 missing。bank_pay_key 总是查该编号对应的结果，缺失时为空串。将实际奖励放在 claimed 分支中，认领与发奖共享外层剧情检查点，异常一起撤销。普通业务拒绝不等于异常，需要先确认可发放再认领。
- 只读函数 `encounter_result('rainbank:rumor',bank_visit)` 返回结果键，未发生返回空串；`encounter_count('rainbank:rumor','lamp')` 返回候选已选中次数。外包可在声明能力并直接依赖后查询，抽取与领取只允许池的所属包。
- 记录随本周目的槽存读，重开周目清零。停用包时记录休眠，启用后复核池与候选身份；发布后应保留用过的键。每次正式触发会留下记录，编号应对应有意义的机会。空池回退同样保留。读入抽取**之前**的旧槽时，该机会仍未发生；引擎不回卷全局随机序列。
- 旧 [sample_pool](game-dsl-v3.md#分域读写借招和候选池) 仍按原来的抽后准入、重试与固定项抽数规则工作。
