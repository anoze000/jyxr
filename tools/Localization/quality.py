"""Translation coverage, semantic validation and layout triage. Never infer success from fallback."""
from collections import Counter, defaultdict
import re
from struct import unpack_from
import unicodedata
from common import compact, digest, public_book, read, read_rows, require, table, write


def cmap(font):
    """Unicode coverage of one uncompressed TrueType/OpenType face (cmap 4/12)."""
    raw = font.read_bytes()

    def u16(pos):
        return unpack_from(">H", raw, pos)[0]

    def u32(pos):
        return unpack_from(">I", raw, pos)[0]

    require(raw[:4] in (b"\x00\x01\x00\x00", b"OTTO"), f"需要单字体 TTF/OTF：{font}")
    root = next((u32(p + 8) for p in range(12, 12 + 16 * u16(4), 16) if raw[p:p + 4] == b"cmap"), None)
    require(root is not None, "字体无 cmap")
    glyphs = set()
    tables = {root + u32(i + 4) for i in range(root + 4, root + 4 + 8 * u16(root + 2), 8)
              if u16(i) == 0 or u16(i) == 3 and u16(i + 2) in (1, 10)}
    for p in tables:
        if u16(p) == 12:
            for j in range(p + 16, p + 16 + 12 * u32(p + 12), 12):
                start, stop, glyph = unpack_from(">III", raw, j)
                require(start <= stop <= 0x10ffff, "非法 cmap 12 区段")
                glyphs.update(range(start + int(glyph == 0), stop + 1))
        elif u16(p) == 4:
            stride = u16(p + 6)
            for j in range(p + 14, p + 14 + stride, 2):
                end, start = u16(j), u16(j + stride + 2)
                delta = u16(j + stride * 2 + 2)
                offset = j + stride * 3 + 2
                distance = u16(offset)
                for code in range(start, end + 1):
                    glyph = u16(offset + distance + 2 * (code - start)) if distance else code
                    if (not distance or glyph) and (glyph + delta) % 65536:
                        glyphs.add(code)
    require(glyphs, "未读到 Unicode cmap 4/12")
    return glyphs


def check(engine, workspace, source, tag, output, stamps=None, font=None, limit=30,
          observations=None, origin="待校对", buttons=None, confirmations=None):
    public = not (workspace / "index.json").exists()
    doc = public_book(engine, workspace) if public else read(workspace / "index.json")
    tag = engine("language", tag=tag)
    default, mod = doc["sources"], doc["mod"]
    rows, issues = read_rows(engine, source)
    saved = read(stamps) if stamps else None
    confirmed = read(confirmations) if confirmations else {}
    require(all(k in default and k in rows and rows[k]["value"] == default[k] and
                isinstance(note, str) and note.strip() for k, note in confirmed.items()),
            "同文确认表需要有效键及非空确认依据")
    glyphs = cmap(font) if font else None
    limits = read(buttons) if buttons else {}
    require(limit > 0 and all(k in default and type(n) is int and n > 0 for k, n in limits.items()),
            "按钮预算需要有效的本包键和正整数")
    by_key = {}
    for r in doc["slots"]:
        by_key.setdefault(r["key"], r)
    stats, report, detail = defaultdict(Counter), [], []
    invalid = set()

    def add(k, at, reason, advice, level="静态", bad=True):
        r = by_key.get(k, {})
        module = r.get("module", "other")
        pos = f'{r["file"]}:{r["line"]}' if r else "语言目录"
        report.append([mod, tag, module, k, pos, at, level, reason, advice])
        stats[module][reason] += 1
        if bad:
            invalid.add(k)

    for issue in issues:
        add(*issue)
    keys = list(rows)
    values = [x["value"] for x in rows.values()]
    valid = engine.batch("validate", [[v, default.get(k, "")] for k, v in zip(keys, values)])
    tokens = engine.batch("tokens", values)
    originals = engine.batch("tokens", [default.get(k, "") for k in keys])
    for k, value, ok, markers, expected in zip(keys, values, valid, tokens, originals, strict=True):
        at = rows[k]["at"]
        if k not in default:
            add(k, at, "无效引用", "默认语言没有对应键，请核对目标包及版本")
            continue
        if saved is not None and saved.get(k) != digest(default[k]):
            add(k, at, "过期", "重新核对当前原文后再更新源文指纹")
        if not ok:
            def subset(parts, start):
                return [x for x in parts if x.startswith(start)]
            if subset(markers, "@") != subset(expected, "@") or re.search(r"@(?:text|loc)\(", value) and not subset(markers, "@"):
                reason = "无效引用"
            elif subset(markers, "[") != subset(expected, "["):
                reason = "标记损坏"
            else:
                reason = "占位错误"
            add(k, at, reason, "核对变量、格式、标记顺序与引用：" + compact(expected))
        plain = value
        for marker in markers:
            if marker.startswith("["):
                plain = plain.replace(marker, "")
        if glyphs is not None:
            missing = sorted({ord(c) for c in plain if not c.isspace() and ord(c) not in glyphs})
            if missing:
                add(k, at, "基础字体缺字", "实测系统补字：" + " ".join(f"U+{n:04X}" for n in missing),
                    "静态风险", False)
        if k in limits or by_key.get(k, {}).get("field", "") == "option" or ".label." in by_key.get(k, {}).get("field", ""):
            width = max((sum(0 if unicodedata.combining(c) else 2 if unicodedata.east_asian_width(c) in "WF"
                             else 1 for c in line) for line in plain.splitlines()), default=0)
            if width > limits.get(k, limit) or "\n" in plain or "\r" in plain:
                add(k, at, "长按钮", f"最长行约 {width} 半角单位，需测换行、滚动及点击区", "需实测", False)
    for obs in read(observations) if observations else []:
        k = obs["key"]
        require(obs["mod"] == mod and obs["language"] == tag and k in rows and
                obs["sha256"] == digest(rows[k]["value"]) and obs["evidence"] and
                0 < obs["available"] and 0 <= obs["content"], f"实测材料与译文不符：{k}")
        if obs["content"] > obs["available"] and obs["clipped"] is True:
            add(k, rows[k]["at"], "已观察溢出", f'{obs["content"]}/{obs["available"]}：{obs["evidence"]}',
                "实测记录", False)
    total = Counter()
    retired = set(doc.get("retired", []))
    invalid_rows = set(invalid)
    approved = 0
    for k in sorted(default):
        module = by_key.get(k, {}).get("module", "other")
        if k not in rows and k not in invalid:
            add(k, "—", "缺译", "补译；运行时回退不计入已译")
        state = ("待修正" if k in invalid_rows else "缺译") if k in invalid else origin
        if k not in invalid and tag != doc["default"]:
            if k in retired or k in by_key and by_key[k]["status"] == "歧义待确认":
                state = "歧义待确认"
            elif rows[k]["value"] == default[k] and k not in confirmed:
                state = "同文待确认"
            elif saved is None:
                state = "来源未核"
            elif origin == "人工" or k in confirmed:
                state = "已确认"
                approved += 1
                stats[module]["已确认"] += 1
        stats[module]["应有"] += 1
        stats[module]["格式有效"] += int(k not in invalid)
        total[state] += 1
        detail.append([mod, tag, module, k, state, rows.get(k, {}).get("at", ""), confirmed.get(k, "")])
    columns = ["应有", "格式有效", "已确认", "缺译", "过期", "重复键", "占位错误", "标记损坏", "无效引用", "格式错误",
               "基础字体缺字", "长按钮", "已观察溢出"]
    output.mkdir(parents=True)
    table(output / "问题.csv", ["包", "语言", "模块", "键", "来源", "译文", "级别", "问题", "建议"], report)
    table(output / "分册.csv", ["包", "语言", "模块", "来源类别", *columns],
          ([mod, tag, m, origin, *(s[c] for c in columns)] for m, s in sorted(stats.items())))
    table(output / "逐键.csv", ["包", "语言", "模块", "键", "状态", "译文位置", "确认依据"], detail)
    result = dict(mod=mod, tag=tag, scope="公开模板" if public else "完整工作目录",
                  expected=len(default), valid=len(default.keys() - invalid),
                  confirmed=approved, statuses=dict(total), issues=dict(Counter(x[7] for x in report)), invalid=len(invalid),
                  font=digest(font.read_bytes()) if font else None, fingerprints=stamps is not None,
                  observations=observations is not None)
    write(output / "摘要.json", compact(result))
    return result
