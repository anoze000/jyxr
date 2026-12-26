# 联合付款和高级改造

本协议按主包的本地档案及所选存档结算。能力版本均为 1.0，在提供表的包中必选，不能借用另一个包的声明。配置使用 data 目录下的 JSON 数组。原版及未绑定商品保留旧价和抽样方式。

## 同时支付银两与元宝

在商品原定义中填正整数 price、premiumPrice，并定义物品奖励。再必选 economy.payments，提供 payment-offers.json：

```json
[{"id":"weaver","shop":"market","product":"ticket"}]
```

绑定键为 shop:包ID:报价ID，保持稳定。商品非周期，maxClaims 省略或 1，不接受重复绑定。商店提示整单价格，禁用快速购买，仍受解锁、共享限购、库存上限限制。供货单位是一单，交付数量取奖励 quantity。出售不解锁，读旧手动槽不复制奖励；要恢复本次交付，应读付款后的自动槽或之后保存的手动槽。仅支持同一主包下的本地单写者，不支持不同主包之间转移货币。

剧情所在包必选 economy.payments。例：

若同时必选 [text.languages 1.1](language-packs.md#给剧情加语言键)，可用 `buy_offer('market','ticket','order','@loc(ask)','@loc(yes)','@loc(no)')` 增加附加提示、购买和取消按钮文案。原报价、自动存档提示与业务键继续由引擎提供，原三参数写法如下。

```text
# 市集
buy_offer('market','ticket','order')
if offer_paid('market','ticket')
  enabled = 1
```

order 为 applied、replayed、insufficient、cancelled、stale、missing、limit 或 rejected。order_silver、order_yuanbao、order_quantity 是本次实扣与实得；仅 applied 为正。offer_paid 表示档案曾付（含本段已暂扣），与是否还持有该物品不同。每次发奖只应对本次 applied 分支；常驻资格可用查询。无效静态引用装配报错。确认期间余额改动后补回、档案更换或装备失效，旧确认不能成交；换档或退出使请求失效，不向新槽发布结果。

## 高级装备报价

配方所在包必选 equipment.crafting 和 equipment.refining；有元宝另必选 economy.payments。调用包使用既有 equipment.crafting 指令 `forge_equipment('weave','work','a')`，a 是穿戴者成员键，省略则从背包选择。以下两条示例分别使用已存在的材料、装备及随机词条表。

```json
[
  {"id":"weave","item":"coat","mode":"append","maxGroups":10,"table":"cloud","material":"thread",
   "offers":[
     {"label":"普通","chance":0.9,"success":{"yuanbao":1,"quantity":1},"failure":{"yuanbao":1,"quantity":1}},
     {"label":"七组必成","minGroups":7,"maxGroups":7,"success":{"yuanbao":17,"quantity":4}},
     {"label":"九组必成","minGroups":9,"maxGroups":9,"success":{"yuanbao":100,"quantity":20}}
   ]},
  {"id":"targeted","item":"coat","mode":"replace","material":"thread","targets":{"max_hp":5,"max_mp":3},
   "offers":[{"label":"定向","minRound":6,"maxDraws":1,"success":{"quantity":2},"keep":{"quantity":1}}]}
]
```

|字段|含义|
|---|---|
|offers|1–32 个独立报价，label 在本配方唯一，按配置顺序列出所有匹配项。每次单组操作，省略旧配方的价格、失败价和概率；未提供 offers 的配方仍用旧规则。|
|minGroups/maxGroups、minRank/maxRank|操作前的附加组数 0–32、阶位 0–100，闭区间。固定词、升阶属性不计入。配方外层 maxGroups 另控操作容量，默认 3，追加后不得超过。|
|minRound/maxRound、minLevel/maxLevel、wearerLevel|周目从 1 起，装备等级下限默认 0，省略上限表示不限；穿戴人等级下限默认 0，大于 0 时背包件不适用。|
|success、failure、keep|完整费用对象，silver、yuanbao、quantity 为非负整数，quantity 指配方 material。成功价必填；失败默认免费，保留默认按成功价。空对象为免费，失败和保留每项不得高于成功价。正项才显示，选贵档不足直接拒绝。|
|chance、maxDraws|成功率 0–1，默认 1；0 和 1 不抽成功率。轮数默认 0 表示确认后直接处理，1 表示看候选再采用或保留，2–12 可重抽且需要随机表。升阶直接结算。先验能支付成功价，未确认不抽。|
|targets|替换配方可用本装备的“属性→定向值”表，和 table、stats 互斥。排除其他保留组占用的属性，原位属性可重选。按原组位置替换，locked 按 1 起算；复合组整体保留。|

多轮每次从原件生成一个完整草案，不把上一轮的结果叠到新草案。仅保留本次会话内所有成功候选。无可用方案的首轮失败直接结算；已有候选时后续失败仍可采用较早方案。选择任何一轮只收一份成功价，其余成功轮收 keep，每次失败收 failure；保留原件则所有成功轮收 keep。只有下一轮所有结果都付得起才提供重抽。例：成功 5、保留 1、失败 2，先成功再失败，采纳第一轮共收 7，保留旧件共收 3。明确选择保留与等待过期分开处理；选中和原件相同的结果按采用价返回 unchanged。锁组、换装、材料修订、余额修订或会话变更导致失效时不提交。旧票据不能重放；再次主动确认为新订单。

高级配方在原 work_instance、work_before、work_after、work_silver、work_material 之外写 work_yuanbao、work_attempts、work_offer。状态为 changed、unchanged、kept、kept_paid、failed、failed_paid 或未成交原因（如 ineligible、stale、cancelled、insufficient、locked、no_pool、full、rank、conflict）。收费材料由引擎扣一次，剧情不得重复扣。升阶保留原实例；原栈仅在改变时拆一件。单次高级改造最多一类材料。击杀、战斗时点等另由战斗规则决定。

## 持久化与恢复

- 银两、装备、材料与限购属于槽，元宝属于档案；联合商品用稳定键，收费改造用独立尝试键。凭据带相同随机标识，不消耗玩法随机序列；无凭据不写 Payments。版本 24 存档、版本 6 档案沿用原格式并增加可选字段。读取有凭据的槽需保留支付能力和对应档案；反向允许档案有更多已付项。
- 有元宝实付的交易在最外层流程成功后将更新自动槽，即使常规自动存档关闭。作者应把结算安排在有队长、有效地图且可恢复的段落，结算后再开启下一周目。持久化前失败会恢复执行检查点及首次暂扣前的元宝；不把任意剧情对其他档案字段的写入纳入此保证。
- 本地客户端先持久化完整的 profile.json.payment，再写自动槽和档案，最后移除记录。日志落盘是提交点；后续文件暂不可写则保留恢复记录。启动、读档和写盘前按同一结果补写，不重新抽数、扣费或交付。凭据冲突时拒绝覆盖。单独构造 GameSession 的工具默认只做内存提交，需显式绑定持久化回调才会写盘。
- [联合支付验证](../tests/Game.Tests/PaymentTests.cs) · [高级改造验证](../tests/Game.Tests/RefiningTests.cs) · [基础配方](mod-data-patching.md) · [剧情 DSL](game-dsl-v3.md)
