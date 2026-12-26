# 离线本地化工具 · 作者与译者

[语言文件规范](language-packs.md) · [命令行入口](../tools/Localization/loc.py) · [解析工程](../tools/Localization/Localization.csproj) · [发布、导入与授权](language-distribution.md)

交给外部译者时，使用 `template` 从提取结果按键导出允许公开的子集，再用 `addon` 制作独立译包。`publish` 默认明文，可选打包或加密；`install` 预检并导入独立译包。完整工作目录留给作者。

使用 Python 3.14 标准库、项目指定的 .NET SDK。在 JYXR 仓库根目录执行。每次输出都要指定一个不存在的新目录，放在输入目录之外。示例中的 `work`、`copy` 等是本地工作目录，勿放进自己的内容包。若命令异常退出，保留错误位置，修正后用新的输出名。

```powershell
dotnet build tools/Localization/Localization.csproj
python -X utf8 -B tools/Localization/loc.py extract mods/river work
python -X utf8 -B tools/Localization/loc.py convert mods/river work copy
python -X utf8 -B tools/Localization/loc.py restore copy restored
```

若使用独立构建，改用 `dotnet build tools/Localization/Localization.csproj --artifacts-path build`，在各子命令前加 `--dll build/bin/Localization/debug/Localization.dll`。平时只需编译一次，更新引擎解析器时重建。

## 起步：直接写剧情，完成后再提取

可在 extract 末加 `--listing` 生成启动器包名与简介键；已有 nameKey、descriptionKey 自动沿用。保留原值，简中源文变化时同时改清单明文和对应默认分册。详见[原版示例与更新流程](original-bilingual.md)。

- `extract` 读包根的 mod.json、数据和脚本，默认源语言 zh-Hans，首次可指定 `--tag`。已有目录沿用清单默认语言。维护人员可用 `--seed 已绑定副本` 接收同包、同版本、同结构且逐槽原文一致的旧键与译文，适合一次性迁移。
- 翻译者编辑 `work/language/<语种>/*.yml`。新语种先复制默认分册到新目录，保留键并登记到 `language/manifest.json`，只换冒号后的 JSON 字符串。换行写 `\n`。既有包的源句改动先在作者源文件完成再提取。每个语种单独保留开始翻译时的 `sources.json`；校对后才更新对应指纹。
- `上下文.csv` 按使用位置列出文件、对象或段、行列、说话人、用途、受保护变量和标记。CSV 是对照表，易被表格软件解释成公式的首字符前加单引号；实际值看 YML 和 `index.json`。上下文和逆转账可能包含剧情或私有内容，只供本地审阅。另看 `人工核对.csv`、`过期待核.csv`。默认目录中只有键、没有使用点的行仍随分册保留。
- `convert` 输出 `copy/package`，补必选 text.languages 1.1。已有低版本或可选声明须先由作者确认升级。原脚本、数据和语言文件变动会阻止使用旧提取结果。普通剧情使用完整的 `@loc(...)`，数据使用 `$loc` 与原值，称谓追加显示引用，模板保留正文并增加 `languageKey`。运行时不查离线索引。
- 同时保存 `reverse.json`、`prior/`（原先存在的语言文件）和转换差异。还原时使用整个 copy，按副本中文字位置和词法逐处逆转，写 `restored/package` 及还原差异表。支持 UTF-8（可有 BOM）、带 BOM 的 UTF-16／32 大小端源文件；语言分册固定 UTF-8。任何转换后再编辑的文件都要先另存，逆转拒绝文件增删或字节变化。
- 工具只处理已知定义中的显示字段、剧情正文与显示参数、规则说明和阅读模板。程序参数、条件、路径、语音标识、内置客户端文案、补丁操作、依赖包引用和 `@text`／`@option` 不自动重写。已有整套 locales 的阅读模板需人工核对各语种结构。使用多包时分别提取，最终仍按实际装配顺序验证依赖、资源和有效段。命令检查本包分册及脚本结构，不等同于启动游戏。

## 更新与合并

```powershell
python -X utf8 -B tools/Localization/loc.py extract mods/river work2 --previous work
python -X utf8 -B tools/Localization/loc.py merge work work2 base_hant left_hant right_hant merged
python -X utf8 -B tools/Localization/loc.py check work2 merged report --tag zh-Hant --stamps merged/sources.json --font src/Game.Godot/assets/font/LXGWWenKaiMonoGBScreenMini.ttf
```

- 版本更新务必传上次工作目录。显式键、带 ID 的对象和可确认的未改段优先。插行、调序或整段移文件时尝试唯一匹配。改文、原绑定消失、同句多解和并发修改留档；原位置无法确认的句子分新键，保留候选旧键。自动续键的旧译和本次包内译文不一致时都留待核对。保留每版工作目录，已退役的键不会再自动分给新句。
- 三方合并输入是**同一语种的三个完整分册目录**，依次为共同底稿、甲、乙。缺少一条代表删除。未改、一方修改或两人一致才进入 merged.yml；更改原文、歧义、未知键、占位损坏及冲突看合并.csv 和 review.json。并行翻译同一版可把前两个目录都设为 work。人工核完把合并结果作为一个新分册登记，替换相同键的旧分册，重新检查。
- `check` 只查指定译文目录中的 .yml，不读取其他语言作回退。检查清单内完整性用 convert。逐键表、分册表、问题表和摘要分别记录格式有效、缺译、同文待确认和确认状态。用 `--origin 机器转换` 标初稿；只有人工校对后才用 `--origin 人工`。无指纹不计确认，简繁同文可用 `--confirmations` 提供 JSON 对象（键 → 确认依据）。冲突或静态错误返回非零；即使成功也请查看待核清单。
- 可选 `--font` 读取单字体 TTF/OTF Unicode cmap 4/12，列出需补字的码位。选项默认单行 30 半角单位，`--limit` 调整，`--buttons` 接受键 → 半角预算的 JSON 对象。预算超出需在实际字体、字号、换行和缩放下复核。实测后 `--observations` 读取 JSON 数组，每项含 mod、language（规范语种）、key、sha256（实际译文 UTF-8）、available、content、clipped、evidence；仅尺寸超出且确认裁切的记录列为已观察溢出。证据需写明环境和截图位置。
