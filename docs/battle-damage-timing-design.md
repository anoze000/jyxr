# 战斗伤害 Timing 设计

> 以「当前实现与设计边界」为准。后文说明各 timing 的职责和可组合方式。
> Effect、Context 和消息流总览见 `battle-runtime-architecture.md` 与
> `battle-effect-phase-hook-design.md`。

## 目标

本文只定义伤害相关 timing 的职责边界，不讨论完整战斗状态机。

本文目标：

- 明确每个 timing 允许放哪些类型的效果
- 明确普通伤害与真实伤害分别走哪些 timing
- 避免把“命中前拦截”“防御修正”“扣血后触发”混在同一个 timing

## 当前实现与设计边界

所有气血伤害进入 `BattleEngine.ApplyDamage` → `BattleDamageResolver.Apply`。
不可变 [BattleDamageSpec](../src/Game.Core/Battle/Damage/BattleDamageSpec.cs) 将来源、命中方式、减伤方式和
允许的响应分开。只有 `Standard` 计算普通攻防；其余由效果传入数值。承伤前的封顶、反弹、转移、分摊、吸收均有独立开关。

| 默认策略 | 命中 | 数值 | 承伤前 | 受击后 | 攻击侧与吸血 |
|---|---|---|---|---|---|
| 普通技能 | 判定 | 普通公式 | 有 | 有 | 有 |
| 左右互搏等追加 | 必中 | 独立 | 有 | 有 | 每段一次 |
| 火枪、襄儿的心愿 | 判定 | 独立 | 有 | 有 | 有 |
| 同归剑法、天地同寿的对敌部分 | 必中 | 独立 | 无 | 有 | 有攻击侧响应，禁止吸血 |
| 其他固定公式绝技的对敌部分 | 必中 | 独立 | 无 | 有 | 有 |
| 同归剑法、天地同寿自损 | 必中 | 施法代价 | 无 | 有 | 无 |
| 斗转星移、五行阵、八卦阵的二次承伤 | 必中 | 已分配数值 | 无 | 有 | 不独立结算；八卦阵可选择合并 |
| 中毒 | 必中 | 周期公式，至少留 1 HP | 无 | 无 | 无 |

受击后包括 `OnDamageTaken` 及敌方造成实损时的回怒判定。任一来源造成致命实损都会独立执行
`BeforeDefeated`，无人拦截才发出战败事实、`OnDefeated` 和范围效果清理。来源侧最后执行
`OnDamageDealt` 并按实际扣血量一次取整吸血。普通技能另有 `OnHitConfirmed` 和技能 Buff 步骤，
独立公式不自动复制这些步骤。火枪由能力显式声明，命中且允许附加效果时再结算技能 Buff。见[审计记录](audit-battle-effects.md)。

## 核心原则

- 命中判断与伤害数值结算分开
- 防御体系与受伤事实分开
- 真实伤害绕过防御，不绕过受伤事实
- timing 按职责划分，不按某个具体技能命名

## 四个核心 Timing

### BeforeHitResolved

语义：

- 这一下是否算命中
- 这一下是否被直接拦截为 MISS / 无效命中

允许放的效果类型：

- 闪避
- 必中
- 破闪避
- 易容
- 溜须拍马
- 其他“命中是否成立”的判定

不应放的效果类型：

- 按攻击/防御/暴击修改伤害值
- 依赖“本次伤害数值”的减伤
- 受伤后触发

典型结果：

- 命中
- MISS
- 命中成立但禁止后续附加效果

当前适合挂载的 effect 原语：

- `cancel_hit`
  - 用于闪避、易容、溜须拍马这类直接让本次命中失效的效果
- `remove_buff`
  - 仅在“命中判定成立后立刻破功”这类场景使用
  - 典型例子是 `易容` 奇袭后移除自身 buff
- 其他 effect 原语默认不建议挂在这一层

### BeforeDamageCalculation

语义：

- 命中已经成立
- 现在进入普通伤害公式的数值修正

允许放的效果类型：

- 攻击乘区
- 防御乘区
- 暴击率修正
- 暴击倍率修正
- `final_damage` 修正
- 常规增伤
- 常规减伤
- 乾坤大挪移
- 宝甲
- 神经病
- 鲁莽

不应放的效果类型：

- 闪避
- 斗转星移
- 不老长春
- 受伤回怒

说明：

- 该 timing 只服务普通伤害
- 真实伤害不走这一层
- `final_damage` 只表示普通伤害公式内部的最后一层纯数值修正
- `final_damage` 不负责分摊、转移、溢出转资源、清零并回血这类带副作用的落血改写

当前适合挂载的 effect 原语：

- `modify_damage_context`
  - 这是这一层的主力原语
  - 常见字段：
    - `source_attack`
    - `source_attack_low`
    - `source_attack_high`
    - `target_defence`
    - `critical_chance`
    - `critical_multiplier`
    - `final_damage`
- 不建议在这一层挂：
  - `cancel_hit`
  - `add_rage`
  - `set_rage`
  - `set_action_gauge`
  - `add_hp`
  - `add_mp`

### BeforeDamageApplied

[分段伤害配置](battle-damage-stages.md) 在此之前完成格挡和限伤。此处允许 intercept_hp 严格比较预计剩余生命，先写活人生命再改待扣；其后仍可改伤，统一扣血后记录最后待扣及实扣。通知招式不产生额外施放。

语义：

- 命中已经成立
- 当前已经得到一个伤害值
- 但目标还没有真正扣血

允许放的效果类型：

- 依赖“本次伤害值”的防御性改写
- 伤害封顶
- 伤害减半
- 伤害分摊
- 伤害转移
- 斗转星移
- 不老长春
- 其他“拿到伤害值后，再决定怎么落血”的效果

不应放的效果类型：

- 闪避
- 攻击/防御/暴击的公式修正
- 受伤后触发

说明：

- 这一层本质上是“伤害落地前的防御与反制”
- 如果某个机制需要读取本次最终伤害值，但又会改写伤害落点，应放在这里

当前适合挂载的 effect 原语：

- 当前运行时已提供 `BeforeDamageApplied`，并以 `modify_damage` 和少量 custom effect 承载落血前改写
- 后续主要会落到这里的 effect 方向：
  - 伤害封顶
  - 溢出转资源
  - 分摊 / 转移
  - 反弹 / 反制
  - 清零并回血
- 已有原语中，原则上只有“确实依赖最终伤害值并带副作用”的将来专用 effect 才应进入这一层
- `modify_damage_context` 不应继续承担这类职责

### OnDamageTaken

语义：

- 目标已经实际扣血
- 现在处理“受伤之后”的反应

允许放的效果类型：

- 受击回怒
- 受到伤害后触发被动
- 受伤叠层
- 受伤后回血/回蓝/回能量
- 受伤统计
- 受伤后的表现事件

不应放的效果类型：

- 闪避
- 命中拦截
- 普通伤害公式修正
- 斗转星移
- 不老长春

说明：

- 这一层看的是“最终实际损失了多少 HP”
- 如果伤害被完全拦截或被改写成 0，则不应进入这一层

当前适合挂载的 effect 原语：

- `add_rage`
  - 受击回怒
- `apply_buff`
  - 受伤后叠层或追加状态
- `add_hp`
  - 受伤后回血
- `add_mp`
  - 受伤后回蓝
- `remove_buff`
  - 受伤后消耗某个状态
- `remove_negative_buffs`
  - 极少数“挨打后清异常”机制
- `remove_positive_buffs`
  - 极少数“挨打后破状态”机制
- 原则上不建议在这一层挂：
  - `cancel_hit`
  - `modify_damage_context`

## 普通伤害与真实伤害

### 普通伤害

普通伤害的推荐管线：

1. `BeforeHitResolved`
2. `BeforeDamageCalculation`
3. `BeforeDamageApplied`
4. 扣血
5. `OnDamageTaken`

适用对象：

- 外功
- 招式
- 大部分依赖攻击/防御/暴击公式的伤害

### 独立公式

如果独立公式要求闪避但禁止承伤前改写，使用 `Fixed` 并将 `Hit` 设为 `Roll`：

1. `BeforeHitResolved`
2. 跳过 `BeforeDamageCalculation`
3. 跳过 `BeforeDamageApplied`
4. 直接扣血
5. `OnDamageTaken`

若还允许承伤前反制，使用 `Independent`，见上表。

## 效果归类规则

判断某个效果该挂在哪个 timing，可按下面的顺序判断：

1. 它是在判定“打中没打中”吗？
   如果是，放 `BeforeHitResolved`

2. 它是在改普通伤害公式里的攻击、防御、暴击或最终倍率吗？
   如果是，放 `BeforeDamageCalculation`

3. 它需要先拿到本次伤害值，再决定是否减伤、分摊、转移、反制吗？
   如果是，放 `BeforeDamageApplied`

4. 它要求目标已经真实掉血后才生效吗？
   如果是，放 `OnDamageTaken`

## 典型映射

### 命中前拦截

- 易容：`BeforeHitResolved`
- 溜须拍马：`BeforeHitResolved`
- 闪避类天赋：`BeforeHitResolved`
- 必中类天赋：`BeforeHitResolved`

### 普通伤害公式修正

- 乾坤大挪移：`BeforeDamageCalculation`
- 宝甲：`BeforeDamageCalculation`
- 神经病：`BeforeDamageCalculation`
- 鲁莽：`BeforeDamageCalculation`

### 落血前防御/反制

- 不老长春：`BeforeDamageApplied`
- 斗转星移：`BeforeDamageApplied`
- 分摊/替挡：`BeforeDamageApplied`
- 伤害封顶：`BeforeDamageApplied`
- 溢出转资源：`BeforeDamageApplied`

### 扣血后反应

- 受击回怒：`OnDamageTaken`
- 受到伤害后触发的被动：`OnDamageTaken`

## 非目标

本文不解决以下问题：

- 新增其他周期伤害的内容决策
- 治疗是否需要独立 `BeforeHealApplied / OnHealed`
- 死亡阶段如何覆盖不同伤害来源（当前已有 `BeforeDefeated` 和 `OnDefeated`）
- 多段伤害与一次技能多目标命中的事件聚合

这些问题后续再拆文档。

## 落地建议

- 运行时必须保持 `BeforeDamageCalculation -> BeforeDamageApplied -> TakeDamage -> OnDamageTaken` 的顺序
- 真武七截阵的挡刀属于 `BeforeDamageApplied`；乾坤大挪移和宝甲继续使用 `BeforeDamageCalculation + final_damage`
- 新效果应显式选择命中策略与反应范围
- `BeforeDamageApplied` 只保留真正依赖“本次伤害值”的防御与反制效果，不要再次混入闪避或普通攻防修正
