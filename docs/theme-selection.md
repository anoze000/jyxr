# 主游戏主题策略与选择 1.0

[完整示例](../tools/ThemeCheck/Examples/selection/ui-theme-selection.json) · [简单参数](theme-parameters.md) · [高级资源](theme-resources.md) · [声明式页面](ui-pages.md) · [动态绑定](ui-page-bindings.md)

## 给自己的主游戏设置默认样式

假设主游戏 ID 为 `book100`。将以下两项并入 **mod.json** 现有的 capabilities 数组，复制示例为 **data/ui-theme-selection.json**。更换包 ID 时一并替换键中的 book100。原版没有这份文件，未选择主题时保留原界面。

```json
[
  {"id":"ui.theme-selection","minVersion":"1.0"},
  {"id":"ui.theme-parameters","minVersion":"1.0"}
]
```

首次按示例中的 ink 显示 29 号暖色对白，可改到 lake 的 37 号冷色；玩家自选阅读字号优先。附带 1.1 的继承、条件或反馈时，参数能力的最低版本也填 1.1。只声明策略不用参数能力。扩展包可以用同一个格式附带 themes，**必须删除 policy**。不提供任何选择声明的既有资源包、页面包照常装配。

|主题键|含义|
|---|---|
|original|使用当前组合的原生界面，不加选择系统的参数或布局覆盖。保留玩家阅读偏好，已启用的媒体、字体与既有标题声明仍遵守各自规则。|
|simple:book100:ink|指定包内的完整 game 参数文档。相同 ID 在其他包中不会冒名接替。|
|advanced:style100:ledger|指定有效包提供的高级主题。包须用自己的 ui.pages 或 ui.theme-resources 注册 ledger。相同主题 ID 仍按有效加载顺序覆盖页面和资源槽。|
|local:mist|玩家独立参数文件。作者不能将本机文件写成默认或锁定目标。|

同一包也可以用与高级主题同名的 **simple** 文档提供配色。例如 style100 注册 ledger 页面，又提供 id 为 ledger 的参数文档：选择 advanced:style100:ledger 时同时应用两者，simple:style100:ledger 只改参数。同名参数损坏时两项均不可选。资源槽只提供资源，须有对应页面或样式引用才会显示。仅提供字体映射的包仍按[字体规则](fonts.md)生效。

## 谁能选、失效怎么办

policy 中的 default 必填；省略整个 policy 等同原版自由。将下面任一对象作为 policy 的值：

```json
{"default":"simple:book100:ink","mode":"limited","allowed":["simple:book100:ink","simple:book100:lake","original"]}
```

```json
{"default":"advanced:style100:ledger"}
```

|mode|规则|
|---|---|
|free|允许任一兼容项。个人值无效时用作者默认，默认也无效时用 original。默认是简单主题或 original 时省略 mode 即自由。|
|limited|只认 allowed 的 1～256 个不重复的包内键或 original，须含 default。默认不可用时依声明顺序找首个可用项，全部失效则阻止启动。|
|forced|只允许 default。**主游戏指定高级默认且省略 mode 即强制**，可显式改为 free 或 limited。缺少必需项时回到启动器修复包或选择其他组合，不套用其他布局。|

安装扩展不自动选择，也不能要求启动器绑定。展示策略先于个人偏好。选择 original 表示明确使用原生样式；“还原”清除个人指定，下次随作者更新。临时不合规的旧偏好留在原游戏记录中，恢复允许后可重新使用。需要别包的资源时按 [MOD 依赖](launcher-and-title.md) 安装和启用相关包。

声明用 UTF-8 严格 JSON 对象（最多 2 MiB），version 为 1.0，至少提供 policy、themes 之一。themes 如有须为 1～128 个完整的简单主题；同包 ID 唯一、键区分大小写。不识别的策略、越权声明、重复字段、错误能力会拒绝装配；个别样式参数损坏则单独列为不可用。必需资源及布局仍走各自装配校验。

## 宿主接入和恢复

- 启动器和游戏的本地参数文件分别位于项目数据根的 `launcher/themes/launcher/<id>.json` 和 `launcher/themes/game/<id>.json`，scope 分别是 launcher、game，文件名和 id 对应。只读本层 JSON，游戏候选按本次资源重新校验。玩家选择随启动器设置保存，按主游戏 ID 分开，不随存档移动。安装或导入入口由主题管理器接入。
- 宿主取当前 ModLauncherPanel 或 UIRoot 的 [ThemeSelection](../src/Game.Godot/UI/ThemeSelection.cs)。Choices.Available 是已通过样式校验的项，再查 Policy、CanSelect 和 Issues。Refresh 重新读取本地文件；包变更必须重新装配。Effective 是现在的选择，Preference.Selected 是个人选择，Pending 是候选，Rejected 表示不可用或受限项。
- 在主线程调用 Select(完整键)、Restore()、CancelPending()。简单主题和原版间即时切换；重复选中可更新个人意图而不重画。刷新时保留当前故事请求、焦点和阅读进度；旧手势需重新按下，限时选择按原有时钟运行。只影响已接入的控件。
- 跨高级主题边界时返回 RestartRequired，当前页面继续使用旧主题。关闭客户端后重新启动并进入该游戏，成功发布才确认；同进程切游戏不算重启。待还原记为 default，重启后按当时作者默认重新求值。待选扩展缺失会保留原选择和待选键，可修复再试或取消。若是主游戏自身强绑缺失则优先阻止进入。PCK 变更仍按资源包重启约束处理。
- 不支持的显式选择抛出 ThemeUnavailableException。保存失败保留旧偏好；调用方应展示失败并允许重试。过期对象不得继续提交。开发参数 `-- --ui-pages=ledger` 仅在策略允许时临时预览，不写偏好或确认待生效项。
