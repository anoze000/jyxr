# 离线检查与存档副本

在源码根用 Python 3.13 或更高版本执行。两个工具均独立于游戏，输出 JSON。先关闭正在写档的客户端。下面只用自建工作目录举例。

## 有序的定义与引用

`python -B -X utf8 tools/CheckSourceLinks.py normalized.json`。输入由转换者按来源顺序生成，例如：

```json
{
  "definitions": [
    {"type":"story","key":"渡口","source":"甲:7","body":{"options":["进","退"]}},
    {"type":"item","key":"渡口","source":"甲:9","body":{}}
  ],
  "references": [
    {"type":"story","key":"渡口","source":"乙:1","option":2}
  ]
}
```

type、key、source 必填。停用行写 enabled:false。定义的 body 必须是对象。policy 省略即 unique；first 保留在先项，replace 整条替换，extend 仅限同一非空 pack，保留已有键，只补缺键。按类型和键查最终定义，选项从 1 起。trace 看裁决和来源，errors 列失败；有错退出 1，不要把候选当成装配成功。清单只覆盖调用方列出的引用，非脚本解析器，产物仍需经过游戏内容加载器。

## 备份与恢复

`python -B -X utf8 tools/SlotCopy.py work/userdata work/backup` 默认仅预览，查基础目录及每个主游戏的 saves。可多次传 `--game packId` 指定包，基础目录用 `--game .`。手动槽为 1～30，加快速和自动，保留各自文件名。预览核准后给同一命令附 `--confirm 清单中的digest`。恢复时交换两个目录，重新预览。要求独立普通文件；同名异内容记冲突，不覆盖。源缺失、已同与新建分开；冲突或失败退出 2，逐项检查结果。源或目标变化需重做预览。

仅复制槽文件。档案、联合支付日志和设置不随槽迁移，因此不能用它完整克隆游戏、回滚限领或解决主游戏不匹配。版本映射见[运行时架构](runtime-architecture.md)。
