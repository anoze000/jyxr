# 战斗模式与场次

同一战场可由普通剧情、试炼和竞技入口复用。战场定义保留地图、站位与参战者；模式是一组可继承的规则，入口指向一个战场和一个模式，并记住原选项。每次进入生成新的挑战实例。场序从 1 开始，在同一挑战内递增。两个选项即使指向同一场地，也不按场地名合并。

## 作者配置

选人资格、初始布阵与取消分支见 [battle.modes 1.1](battle-deployment.md)。模板池、首领和随机强化见 [battle.modes 1.2](battle-encounters.md)。阶段、禁技和增援见 [battle.modes 1.3](battle-field-rules.md)。特殊胜负、时限与认输见 [battle.modes 1.4](battle-objectives.md)。手动、自动、强制和中途接管见 [battle.modes 1.5](battle-control.md)。AI 候选、自动用药和回退见 [battle.modes 1.6](battle-candidates.md)。AI 评分、护卫与阶段策略见 [battle.modes 1.7](battle-strategy.md)。[1.8 连续战斗与挑战流程](battle-series.md)按入口启用；[1.9 跨场携带与关间恢复](battle-carry.md)在 series.carry 中声明。[1.10 战斗统计与战果归因](battle-statistics.md)在发起入口的 statistics 中声明。[1.11 奖励生成与可靠结算](battle-rewards.md)在发起入口声明 rewards，统一处理单战或整组连战。以下为 1.0 的基础用法。

定义包必选 `battle.modes` 1.0，存档影响至少 `gameplay`。调用入口的剧情包须自己必选 `battle.modes` 1.0 与 `story.flow` 1.0 或兼容版本。可选声明不能替代必选。按 [MOD 协议](mod-data-patching.md)声明包依赖。

```json
{
  "modes":[
    {"id":"ford.base","parameters":{"roundScaling":false}},
    {"id":"ford.trial","extends":"ford.base","parameters":{"difficulty":"hard","experienceMultiplier":2}}
  ],
  "entries":[
    {"id":"ford.six","mode":"ford.trial","battle":"南贤居_竹甲卫_战斗","option":"sixth",
     "parameters":{"experienceMultiplier":1.5}}
  ]
}
```

文件为 `data/battle-modes.json`。模式和入口各用一套全局键，区分大小写，禁止空白字符，建议加包前缀。允许前向引用；父模式必须唯一、无环。引用最终装配后的战场。重复定义、缺少引用、非法参数和未知字段在装配时拒绝；扩展包可用新键继承，无须修改原定义。

|字段|含义与缺省|
|---|---|
|extends|单一父模式，省略为根模式。|
|option|入口的业务选项键，省略使用入口 id；不从战场、菜单位置或后缀猜测。|
|parameters.difficulty|normal、hard、crazy。省略沿用冒险难度。作用于普通建场、难度天赋、战斗难度规则和既有难度掉落，不回写世界难度。|
|parameters.roundScaling|缺省为真。关闭本场 NPC 周目血内、技能等级增幅及敌方攻防增幅。保留真实周目与其余周目规则。|
|parameters.experienceMultiplier|覆盖普通胜利经验倍率，有限数 0～1000；缺省用战场倍率。0 有效，不改变银两或掉落。|
|parameters.initialFields|按完整字段键合并，进入每场时写入。必须是本包用 state.scoped 声明、作用域 battle、writer 为 rule 的字段，支持 int、number、bool、text。例：{"threepaths:rank":6}。战斗事件通过既有 [rules.windows](battle-event-windows.md) 使用这些值。|

优先级从低到高：原有默认、父模式、子模式、入口局部覆盖。只显式填写的值参与覆盖，false 和 0 也生效。初始字段逐键覆盖。上例本场困难、关闭周目增幅、胜利经验倍率 1.5；父模式与其他入口保持自身设置。

## 剧情与退出

```text
# 三径渡_第六项
battle_entry ford.six
- win
  旁白：第六项试炼通过。
- lose
  旁白：第六项试炼结束。
```

沿用[战斗结果分支](story-authoring.md#战斗结果分支)和现有选人流程。`battle 战场ID` 保留原路径，不带模式资格。引用入口时剧情以入口 ID 建立等待，选人和场景显示使用战场 ID。未声明 series 的剧情入口只自动运行一场。连战在同一挑战下重新选人，沿用原选项，按场次表交回一次终态；跨场存档恢复另行处理。

挑战作用域在选人前创建。场次退出时清战斗域，挑战域留到整个挑战结束。退回、异常、取消、读档换代或关闭会话会使旧请求失效；临时字段不进玩家存档。会话同时只接受一个活动挑战，一个挑战同时只有一个活动场次。每场只接受一次匹配的建场提交，重复请求在创建单位或抽样前拒绝。建场失败关闭本场；上层调用方负责释放挑战。运行期身份仅用于当次活动，不充当跨档战绩键。

完整流程可结合[布阵](battle-deployment.md)、[连战](battle-series.md)与[奖励](battle-rewards.md)配置。
