# 动态说明 · text.templates 1.0

在本包 mod.json 的 capabilities 数组中加入 `{"id":"text.templates","minVersion":"1.0"}`。纯说明包可以声明 `"saveImpact":"none"`。每包独立授权，依赖包声明或 optional 不代替本包必选。移除说明包即恢复原文。只替换指定位置的正文，标题与游戏规则仍由原定义决定。

在 `data/text-templates.json` 写数组，引用最终装配的定义 ID。例如已有外功 wave，就可以写：

```json
[
  {"slot":"external","id":"wave","text":"{name} · {chargeAt}时消耗 {cost} 内力。{available|可用|不可用}",
   "locales":{"en":"{name} · MP {cost} · {available|Ready|Unavailable}"}},
  {"slot":"forecast","id":"wave","text":"{target} 生命 {targetHp} → {targetAfterHp}"}
]
```

## 写法和字段

- 普通值写 `{key}`；条件写 `{key|成立文字|不成立文字}`，两段都必填且不能嵌套。相邻占位各自取值。无上下文或无值显示“—”，不选假分支；0 会显示为 0。插入值不再解析，正文按纯文本显示，不能执行脚本、表达式、BBCode、递归引用或访问任意字段。
- 公共：name 为天赋或技能名，owner、level 为人物名和等级；hp、mp、maxHp、maxMp 为当前值和上限。战场读单位，战外读人物（未记录的当前值为缺值）；hpPercent 为战场生命比例，stat.Bili 等用 StatType 枚举原名读取实际属性。小数按固定小数点显示至多两位，百分比含 %。比较始终基于未舍入值。
- external / internal / special 为外功、内功、绝招的技能提示；招式和奥义不按父技能 ID 套用。skillLevel、baseMp、rageCost、cooldown 是等级、基础内力、怒气费用、当前冷却。战斗中 cost 为当前单次报价，chargeAt 为施放/首次命中/成功/每次命中；可配条件 available、sealed、limited。uses 仅在设次数上限时有值。多段或未生效时最终总扣款可能不同。退出当前行动后不再显示旧报价。
- talent 为人物天赋页。points 为点数，unlocked 判断本体解锁。绑定本天赋唯一 `"counter":"计数键"` 或 `"guard":"致命保护效果ID"`，二选一。具有限次的后继可读 limit 和本场 uses。受击前血线可读 threshold、条件 below；固定保留值 keepHp 只适用于固定 limit 模式；turns 读必授状态定义时长。below 仅表示血线，不代表此次伤害致命、来源符合、状态必授或仍有次数。写法示例：`低于 {threshold}（{below|满足|未满足}），本场剩余 {uses}/{limit} 次`。
- forecast 按外功 ID，在战斗选目标悬停时显示。“预计”由引擎添加。target、targetHp、targetAfterHp 仅指中心格单位及前后生命；afterHp、afterMp、afterCooldown 为施术者施放后生命、内力和技能冷却。取副本施放结束、行动结束处理之前的结果，不汇总波及对象。随机、奥义、预览能力未开启等不能可靠预测时显示结果未定；命令无效提示无法施放。单行请用短句。

## 装配、回退与生命周期

需要独立译包时，本包再必选 [text.languages 1.0](language-packs.md#独立译包)，在希望外置的说明项中加 `"languageKey":"skill.wave.cost"`，并在该包默认分册提供同键同文案的 `text` 原值。每一级按独立译包、本包外置、旧 `locales` 选择。翻译可以调换已有占位的语序、改用受支持的数字格式，并为数量或称谓选择自然表达；不能新增数据读取、改条件、标记、词条目标或其他受保护结构。未加 `languageKey` 时仍用旧式 `locales` 行为。槽位被其他包整项替换时，由新模板决定是否绑定及绑定哪个键。

数量表达使用具名格式，例如 `"{quantity:plural|=0=No attacks|one=One attack|other=# attacks}"`；分类支持 zero、one、two、few、many、other 和 `=数字` 精确值，必须提供 other。`#` 显示当前数量。称谓选择可写 `"{gender:select|male=He studies.|female=She studies.|neutral=They study.|other=They study.}"`，必须提供 other；未识别值或缺少值走 other。称谓分支只能使用现有 gender 信息替代源文中的一个 `{owner}` 占位，不能增加独立读取。`{name}` 也用于技能和天赋，不可作为人物称谓替换目标。数字格式属于展示；公式及其精度不因译文改变。插入的姓名和其他变量始终按字面文本输出，不会再次解析。

同包 slot + id 唯一，跨包按装配顺序后者整项替换（含译文），写入警告与 `History("text","external:wave")`。必填默认 text，locales 至多 32 份，语言标签忽略大小写、下划线视同连字符。例：zh_Hant_TW → zh-Hant → zh → 默认。每份限 1024 个 UTF-16 单元（forecast 单行 96），48 个占位；渲染上限 4096。未知字段、重复键、无目标、错误规则引用、非法占位、译文错误在发布前按包、文件和项定位，保留旧会话。

逐个 Unicode 码点检查当前控件字体（跳过排版空白），缺字继续回退。无法显示时天赋和战外技能用原说明，战斗技能保留实算报价，选点恢复普通操作提示。Godot 按当前语言取文案。可见绑定首次立即、随后约每 200 毫秒读取；换对象重新绑定，读档、切包、换场景、节点离树取消。悬停预览随选择刷新，未声明的技能不请求预测。说明、显示次数和结果不入档，不扣费、不掷真实随机数、不发放奖励。
