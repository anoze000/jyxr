# 音乐、音效与语音绑定 · ui.sound.bindings 1.0／1.1

把声音登记在[媒体索引](media-index.md)，然后在 `data/sound-bindings.json` 里填写触发条件。提供绑定的包须必选 `{"id":"ui.sound.bindings","minVersion":"1.0"}`，提供索引的包另行必选 media.index 1.0。纯声音包可用 saveImpact none。曲目和语音都用 audio 索引键，外部文件放在 assets/audio。下例的 ID 需换成已装配的人物、技能、状态和索引。

```json
[
  {"event":"map","scene":"town","channel":"music","key":"audio/dawn","next":["audio/noon"]},
  {"event":"dialogue","speaker":"船家","channel":"voice","key":"audio/greet"},
  {"event":"cast","actor":"guard","kind":"external","skill":"wind","channel":"voice","key":"audio/call"},
  {"event":"impact","kind":"external","skill":"wind","channel":"sfx","key":"audio/slash","delayMs":60},
  {"event":"buffApplied","buff":"mist","channel":"sfx","key":"audio/bell"}
]
```

|event|筛选和行为|
|---|---|
|menu、map、shop、battle|仅 music。可用 scene 指定地图、商店或战斗定义 ID，menu 不填。进场或回到地图时匹配。全部缺音时走原场景曲目。|
|dialogue|按界面收到的 speaker 原文去首尾空白匹配，整句一次。翻页不重播，结束、取消或跳过丢弃过期请求。|
|speech|战斗发言请求。战斗事件可按 actor 人物定义 ID 过滤。|
|cast、impact、finish|按实算施放者和最终技能匹配。kind 和 skill 同填或同省，种类 external、internal、special、form、legend。cast 随技能名，奥义在开场；impact 随命中演出，每次施放一次；finish 随收招。|
|damaged、healed、damageAbsorbed、hpIntervened、unitDefeated、unitRevived、itemUsed、rested|按已提交事实及当事人匹配。damaged 代表伤害消息，未保证实际扣血大于零。|
|buffApplied、buffRemoved、buffResisted|可按 buff 状态定义 ID 和承受者匹配。|

每包 1–512 项。事件和通道各自匹配。指定人物和技能或状态的组合优先，其次是技能或状态，再是人物，最后通用。指定场景、发言人优先于通用。相同选择条件同包重复拒绝，后包整行覆盖并记录来源 sound。键须有 audio 索引；必需项缺失按媒体协议拒绝装配，可选缺音优先用索引备用文件，仍无可用项时跳过或恢复该处原声。未声明的包沿用原播放方式，剧情 music、sound 指令仍可直接使用。

## 逐句配音

带 `line` 的绑定须在本包必选 `ui.sound.bindings` **1.1**。例如 river 的剧情写 `船家：@loc(boat.welcome)`，在 `data/sound-bindings.json` 写：

```json
[
  {"event":"dialogue","speaker":"船家","line":"loc:river:boat.welcome",
   "channel":"voice","key":"audio/boat/welcome"}
]
```

普通语言键写 `loc:实际目标包ID:键`，高级对白 `@text(river:farewell)` 写 `text:river:farewell`。只接受装配后有效对白使用的键，不能用选项专属键、译文、文件行号或命令参数。相同键复用配音；要区分两处同文录音，给它们不同的键。speaker 仍是原始发言人身份。每个通道按「发言人＋句键 → 句键 → 发言人 → 通用」选择一条，再查[该键的语言变体](media-index.md)。缺译音回原声及其备用，整条链缺失时该句静音；不会再叠加发言人通用音。

在游戏内 [F8](language-packs.md#字幕和配音) 可单独选择字幕、原声或译音。开句已取到的声轨（含延迟请求）不因改偏好重播，下一句重新选择；完成、跳过或切包使旧请求失效。应用失焦取消在播和待播的绑定配音，复焦不补播。配音时长不控制自动翻页、选项期限或分支提交。

## 播放规则

**音乐**：key 是首曲，next 按顺序接续，合计最多 16 首；plays 是成功启动的曲目总次数（0 或省略为循环，最多 10000），跳过缺项。用自然结束的音乐文件，内嵌无限循环的素材不会发出结束通知。默认重复申请同一在播绑定不重启，restart 为 true 时重开。音乐开关与音效开关分开；有声音绑定时失焦临时静音背景乐，复焦服从最新偏好。影片的背景乐暂停可嵌套，暂停与静音相互独立。

**短音**：除场景外均可分别配 sfx、voice。音效可并发，语音全局一路，新的可用语音替换旧语音。相同节点、通道及 key 正在等待或播放时默认合并；restart 可改成替换。相同战斗消息重复投递不重播，独立多击按独立消息处理。delayMs 为 0–10000 毫秒的场景时间，随引擎倍率，暂停时不计时。音效开关同时控制语音，关闭会清掉绑定的短音；战斗队列与读档、切场、人物换代一起失效。复用 SFX 并发池，待播与在播合计最多 32 个请求，满时丢弃。音效匹配替换对应原音效，语音匹配替换奥义喊声；两个通道互不占用对方的匹配位置。播放完成不提交动作，不决定伤害、胜负或剧情续接。
