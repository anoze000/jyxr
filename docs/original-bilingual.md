# 简繁双语 · 从剧情选项到独立译包

## 玩家

游戏文字默认跟随启动器，缺少目标语言时按游戏声明回退。曾手动指定主游戏语言的玩家可以在语言窗口恢复跟随。游戏内 F8 只选择已装配的语言，已呈现的对白、回看和自取人名保留记录。语音、字幕另有偏好。

原版兼容回归使用本地转换的 `jyx-original` 1.1.0.6。原版、英文节选和维护样例均不随本仓库提供。该主包简繁各 15,096 键：5,621 个数据槽、9,473 个剧情槽及包名、简介。默认不含英文；选用英文节选时覆盖 5 键，其余按目录回退。停用并重新应用后，英文不再作为游戏语言候选。

独立译包按目标 ID、版本和源文指纹核对。同级后加载的有效译文优先。有冲突时先看目标、来源、顺序和过期数，停用有问题的译包即可恢复。不要直接覆盖主包文件。

## 作者

例如在自备主包 `river` 的 `data/stories/ferry.story` 中，保留条件、命令、缩进与返回值，只有显示槽使用引用：

```text
# 渡口
：[#style=bold]@loc(ferry.question)
- @loc(ferry.cross)
  change_silver(3)
- @loc(ferry.work)
  change_silver(5)
```

按[分册示例](language-packs.md)写入简体文字。繁体分册使用相同的键，例如：

```yaml
ferry.question: "渡船正要離岸，你打算做什麼？"
ferry.cross: "撐篙送客，賺三兩銀子"
ferry.work: "留下卸貨，賺五兩銀子"
```

新分册须登记在 language/manifest.json。物品 ID 和脚本里的 `river-tea` 保持原值；显示名在数据内用 `{"$loc":"data.items.name_0002","source":"松风茶"}`。包名、简介使用 [nameKey 与 descriptionKey](language-packs.md)，保留明文。可以直接写新句，再用[离线工具](localization-tools.md)提取。首次为自己的包生成启动器键：

```powershell
dotnet build tools/Localization/Localization.csproj
python -X utf8 -B tools/Localization/loc.py extract mods/river work --listing
python -X utf8 -B tools/Localization/loc.py convert mods/river work copy
python -X utf8 -B tools/Localization/loc.py restore copy restored
```

示例从 JYXR 仓库根执行，river 换成自备主包。输出目录须全新。把语言分册连同声明、绑定文件和原资源整体装配；逆转时保留整个 copy。存档仍引用原有 ID。后续版本传 `--previous work`，先核对改文及歧义，再更新翻译。普通直写如「旁白：夜色已深。」保持原文；高级文本保留 `@text` 和条件，只在[阅读模板](reading-text.md)中给允许翻译的片段设 languageKey，变量可换序，不能新增读取、动作或改变分支。另见[标题与渡口示例](reading-walkthrough.md)。

## 译者与维护者

以下以两版自备的维护样例为例：1.0、2.0 各有 wharf（含直写和显式键）、public（只授权 pier）、translation、released。用一份空的隔离游戏根 sandbox，先放入主游戏与 1.0/wharf 到 sandbox/mods，按[导入说明](language-distribution.md)安装 1.0/released，启用 wharf 和 wharf-hant。第一版「渡船到了。」简繁相同，凭提供者 wharf-hant 判断是否命中。以下令 sample 指解压根。

```powershell
python -X utf8 -B tools/Localization/loc.py extract sample/1.0/wharf first
python -X utf8 -B tools/Localization/loc.py extract sample/2.0/wharf second --previous first
python -X utf8 -B tools/Localization/loc.py template second sample/allow.json public2
python -X utf8 -B tools/Localization/loc.py check public2 sample/1.0/translation old-report --tag zh-Hant --stamps sample/1.0/public/sources.json
```

最后一条预期报过期，查 old-report/问题.csv。同版本改文时旧译跳过；升级前停用并移出旧译包和旧 wharf，放入 2.0/wharf。安装旧版译包应因要求 wharf@1.0 被拒绝。译者只改获准的 .yml，核对新原句和占位后，使用新模板的指纹。下列示例采用已修正的 2.0/translation：

```powershell
python -X utf8 -B tools/Localization/loc.py check public2 sample/2.0/translation new-report --tag zh-Hant --stamps public2/sources.json
python -X utf8 -B tools/Localization/loc.py addon public2 sample/2.0/translation addon2 --provider wharf-hant --name 渡口小记繁中 --version 2.0 --tag zh-Hant
python -X utf8 -B tools/Localization/loc.py publish addon2 released2 --template public2 --format plain
python -X utf8 -B tools/Localization/loc.py install released2 sandbox
```

公开范围为 1/1，若对完整 second 检查另有 3 项缺译。重扫后启用，繁中显示「渡船已經到了。」；停用或移出译包并重载后显示「渡船已经到了。」。译者交付的目录仅含 mod.json 与 language，不含玩法副本。
