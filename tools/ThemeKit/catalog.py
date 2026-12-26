"""Build a standalone, searchable theme reference from the shipping catalog."""
import argparse
from html import escape
import json
from pathlib import Path

SOURCE = Path(__file__).resolve().parents[2] / "src/Game.Content/Themes/theme-catalog.json"
LEVELS = {"global": "全局", "component": "通用组件", "page": "页面",
          "pageComponent": "页内组件", "control": "单控件"}
SCOPES = {"shared": "两端", "game": "主游戏", "launcher": "启动器"}


def target(doc, key, item):
    rows = []
    for state, fields in doc["profiles"][item["profile"]].items():
        cells = []
        for name in fields:
            p = doc["parameters"][name]
            kind = p["type"]
            value = f'{p["min"]}～{p["max"]}' if kind == "integer" else doc["types"][kind]
            if kind in ("font", "texture"):
                value = "、".join(k + "（" + SCOPES[v["scope"]] + "）" for k, v in doc["resources"].items()
                                 if v["type"] == kind and (item["scope"] == "shared" or v["scope"] in ("shared", item["scope"]))) or value
            cells.append(f'<li>{escape(p["label"])} <code>{escape(name)}</code> · {escape(value)}</li>')
        rows.append(f'<h3>{escape(state)}</h3><ul>{"".join(cells)}</ul>')
    label, scope, level = escape(item["label"]), item["scope"], item["level"]
    snippet = escape(json.dumps(item.get("baseline"), ensure_ascii=False)) if item.get("baseline") else "沿用上层或当前控件"
    return (f'<details data-scope="{scope}" data-level="{level}"><summary>{label} '
            f'<code>{escape(key)}</code> <small>{SCOPES[scope]} · {LEVELS[level]}</small></summary>'
            f'<p>常态参考：{snippet}</p>{"".join(rows)}</details>')


def guide(doc):
    options = "".join(f'<option value="{k}">{v}</option>' for k, v in LEVELS.items())
    body = "\n".join(target(doc, key, data) for key, data in doc["targets"].items())
    return """<!doctype html><html lang="zh-Hans"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1"><title>JYXR · 主题控件目录</title>
<style>
body{max-width:62rem;margin:2rem auto;padding:0 1rem;background:#faf6eb;color:#193b37;font:17px/1.6 system-ui}
h1,h3{font-family:serif;margin:.5em 0}code{color:#854121;overflow-wrap:anywhere}
header{position:sticky;top:0;background:#143e3a;color:#fff3ce;padding:.8rem;display:flex;flex-wrap:wrap;gap:.6rem;align-items:center}
input,select{font:inherit;max-width:100%;min-width:0;padding:.25rem}input{flex:1 1 15rem}
details{padding:.7rem;border-bottom:1px solid #d4c7ac}details[open]{background:#fffefa}
summary{cursor:pointer}small{color:#615947;margin-left:.5rem}ul{margin:.25em 0}li{overflow-wrap:anywhere}
</style><h1>JYXR · 主题控件目录</h1>
<p>点击展开。用目标键 → 状态 → 字段填写 styles。尺寸为整数设计像素，两端均包含；参考值不会自动写入。
“页面”表示样式范围，整页替换另查页面协议。资源别名须与实际入口相符。</p>
<header><input type="search" aria-label="搜索" placeholder="名称、目标、状态或字段，如 背包、hover">
<select aria-label="范围" id="scope"><option value="">全部范围</option><option value="game">主游戏</option>
<option value="launcher">启动器</option></select><select aria-label="层级" id="level">
<option value="">全部层级</option>""" + options + """</select><output aria-live="polite"></output></header>
<main>""" + body + r"""</main>
<script>
const search=document.querySelector('input'),scopeBox=document.querySelector('#scope'),levelBox=document.querySelector('#level');
const rows=[...document.querySelectorAll('details')];
function refresh(){
  const query=search.value.toLowerCase().trim().split(/\s+/);let count=0;
  for(const r of rows){
    r.hidden=!!((scopeBox.value && !['shared',scopeBox.value].includes(r.dataset.scope)) ||
      (levelBox.value && r.dataset.level!==levelBox.value) ||
      query.some(word=>!r.textContent.toLowerCase().includes(word)));
    if(!r.hidden)count++;
  }
  document.querySelector('output').textContent=count+' / '+rows.length;
}
document.querySelector('header').addEventListener('input',refresh);
refresh();
</script></html>"""


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("output", type=Path)
    path = cli.parse_args().output
    if path.suffix.lower() != ".html":
        cli.error("请选择新的 .html 文件")
    page = guide(json.loads(SOURCE.read_text(encoding="utf-8-sig")))
    try:
        path.parent.mkdir(parents=True, exist_ok=True)
        with path.open("x", encoding="utf-8") as out:
            out.write(page)
    except OSError as exc:
        cli.error(str(exc))
    print(path)
