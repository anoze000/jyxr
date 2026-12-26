# 武学成长、装备研习与附属角色

三张表均放在内容包 data 目录，根为数组，按最终装配的定义 ID 解析。使用包在 mod.json 的 capabilities 里必选对应 1.0 能力。未启用时沿用普通角色、原有技能费用和存档。方案与定义一对一，冲突报错。涉及已存角色或装备时将方案视为结构变化，切包前保留旧组合；无隐式旧档迁入。

## skill.mastery

- mastery.json：id、kind（external 或 internal）、skill、costs 必填。costs 从 1 级起列每级费用，1–1000 个正整数；长度是单门上限，仍受游戏绝对上限限制。等于门槛就升，扣费逐级循环。末项是封顶槽，keepAtCap 默认 true，false 则触顶清空。没有独立表的武学仍用难度、档案、周目。
- points 是目标等级到正整数自由点的映射，如 {"5":2,"10":4}。从已知旧等级跨过时按升序结算。初始高等级、直接创建、开局自动满级、读取存档不追发。遗忘后重学视作新实例。要体验逐级成长，关闭全局新入队满级，或在入队后初次授招。
- castBase 可指定本门施招原始经验。发放一次先套角色已有经验倍率，再加悟性除 insightDivisor 向下取整（0 关闭），最后按 chance 百分比加 bonus，默认 100 和 0。概率 0/100 不取随机。只对正经验算加成。子招和奥义回到实际母技，当前内功与使用招按实例去重。一次连升只结算一次加成。
- train_skill('a','external','step',32) 给在队角色已学的指定门类发经验。mastery_value('a','external','step','level') 的末参数支持 level、exp、cost、max。学习、升级和用书入口沿用现有命令。详情面板显示同一等级和费用。
- practice.json：id、equipment、kind、skill、cost、limit 必填。equipment 是装备定义，skill 必须有同类曲线；limit 为可教到的等级。percent 为 1–10000 的整数百分比，默认 100。角色接收经验时，每件穿戴研习物以原始值独算，逐次向下取整，每满 cost 学一级，达到 limit 清余量。满容量能练旧招，超额暂停；已达上限，战外跳过，战内已有技能仅记录零实得。practice_exp('a','装备实例键') 查询穿戴件。进度随物品迁移，独立于强化阶位。
- 武学进度按人物和门类存等级、经验和方案 ID，研习按装备存方案 ID 与余量。更改曲线含义需换方案 ID 并另行处理迁档。

## party.companions

companions.json 必填 id（方案）、actor（附属人物定义）、skills（可出借的外功定义列表，可空）。本人仍通过普通名册加入，主从命令均接收角色实例键。主人须是正式成员。附属在队或跟随时可生效，后备仍保有设置。可选 masters 限制主人定义，minLevel 默认 1，requirements 是基础属性下限；不把共享后的加成反过来当门槛。无方案即无资格。禁止自指和环。

|剧情调用|结果|
|---|---|
|companion_bind('b','a','status')|绑定或换主，写文本结果；第二参数为空串时解除。|
|companion_enable('b',true)|切换整体装配，初值 initiallyEnabled 默认 true。|
|companion_allow('b','step',true)|单招授权，默认全关。勾选时检查真实持有和白名单。|
|companion_has('b')、companion_master('b','a')|分别查持有和主人。|
|companion_enabled('b')、companion_allowed('b','step')、companion_eligible('b','a')|查开关、勾选和换主资格，查询无写入。|

成功 bound，解除 released；缺对象 missing，成环 cycle。候选不合格按 onFailure 处理：retain 默认保留旧主并报 rejected，clear 清空并报 cleared，assign 记录候选并报 assigned_ineligible。原主也失格优先清空。未满足资格时记录的关系不产生收益。换主与装配均不改授权表。

可配 sharePercent（0–100，默认 0），按主人收到的原始人物经验向每个有效附属分发，向下取整，附属再走自身成长与装备路径，不继续转发。restoreOnLevel 默认 false，开时仅补满升级者血内。借招经验与人物分成独立：施放者付费、记冷却，用出外功归实际持有人；施放者当前内功另收一次，附属当前内功由 trainInner（默认 true）控制。可指定 castBase 和 insightDivisor，原始值为基础加悟性整除，外功用施放者悟性、内功各用本人；单门 castBase 优先。若另设单门悟性追加，两段均生效。

借招与子招沿用来源等级与开放条件，按施放者、来源实例、技能分别计冷却。撤销、关闭、暂离不清冷却，战斗冷却不写进常规剧情存档。借用投影不占学习容量。来源自身的被动词条不会整包复制；需要共享属性或绝招时，另启用 rules.foundation，在 rule-bindings.json 使用 {"kind":"companion","id":"方案键"} 作 source，属性表还需 data.tables。同一条规则取名册中首个有效来源，换主实时重算。
