"""Read a package, assign stable keys and emit an editable default book and context."""
from collections import Counter
from common import (books, child, compact, content, decode, digest, encoding, files, read, require,
                    save_book, table, write)
from scan import characters, data_slots, definition_text, story_slots
from revision import assign, identity


def scan(engine, source, tag, updating=False):
    manifest = decode(content(child(source, "mod.json").read_bytes()))
    mod = manifest["id"]
    primary, values = books(engine, child(source, "language"), mod, validate=not updating)
    primary = primary or engine("language", tag=tag)
    defaults = values.get(primary, {}).copy()
    data = child(source, "data")
    character_file = child(data, "characters.json")
    people = characters(decode(definition_text(content(character_file.read_bytes())))) if character_file.exists() else set()
    doc = dict(format=1, mod=mod, version=manifest["version"], default=primary, sources=defaults,
               hashes={}, structure={}, encodings={}, slots=[], records=0, manual=[])
    for path, file in files(source):
        raw = file.read_bytes()
        doc["hashes"][path] = digest(raw)
        if path.endswith((".json", ".story")):
            bom, codec = encoding(raw)
            doc["encodings"][path] = codec + (" BOM" if bom else "")
        if path.startswith("data/stories/") and path.endswith(".story"):
            rows, shape, count = story_slots(engine, path, content(raw), people, defaults, mod)
            doc["records"] += count
        elif path.startswith("data/") and path.endswith(".json") and (
                path.count("/") == 1 or path.startswith("data/maps/")):
            rows, shape = data_slots(path, content(raw), doc["manual"])
        else:
            continue
        doc["structure"][path] = shape
        doc["slots"].extend(rows)
    return doc, values


def extract(engine, source, output, tag="zh-Hans", previous=None, seed=None, listing=False):
    require(not (seed and previous), "初次引入键和版本维护不能同时使用")
    doc, values = scan(engine, source, tag, updating=bool(previous))
    if seed:
        baseline, values = scan(engine, seed, tag)
        require(not doc["sources"] and (baseline["mod"], baseline["version"], baseline["default"]) ==
                (doc["mod"], doc["version"], doc["default"]), "仅允许同包同版本同默认语言的初始绑定")
        by_slot = {identity(r): r for r in baseline["slots"]}
        require(len(by_slot) == len(doc["slots"]) == len(baseline["slots"]) and
                baseline["structure"] == doc["structure"], "预绑定副本结构不一致：" + str(
                    [p for p,h in doc["structure"].items() if baseline["structure"].get(p) != h]))
        for r in doc["slots"]:
            match = by_slot[identity(r)]
            require(match["key"] and match["value"] == r["value"], "预绑定源文不一致：" + str(identity(r)))
            r["key"] = match["key"]
        doc["sources"] = baseline["sources"]
    old = None
    if previous:
        doc["previous"] = digest((previous / "index.json").read_bytes())
        old = read(previous / "index.json")
    manifest = decode(content(child(source, "mod.json").read_bytes()))
    doc["listing"] = {}
    for field in ("name", "description"):
        declared = manifest.get(field + "Key")
        value = manifest.get(field)
        if not declared and not (listing and isinstance(value, str) and value.strip()):
            continue
        key = declared or "data.mod." + field + "_0001"
        require(isinstance(value, str) and value.strip() and
                (not declared or key in doc["sources"]) and doc["sources"].get(key, value) == value,
                "清单默认值或已登记语言键不一致：" + field)
        doc["listing"][field] = key
        doc["sources"][key] = value
    assign(doc, old)
    slots = doc["slots"]
    keys = list(doc["sources"])
    require(keys, "没有可导出的文本")
    tokens = dict(zip(keys, engine.batch("tokens", list(doc["sources"].values())), strict=True))
    modules = {r["key"]: r["module"] for r in slots}
    modules.update({k: "data_mod" for k in doc["listing"].values()})
    values[doc["default"]] = doc["sources"]
    output.mkdir(parents=True)
    held, inherited = [], 0
    if old:
        retired = set(doc["retired"])
        previous_tag, earlier = books(engine, previous / "language", doc["mod"])
        require(previous_tag == old["default"] and earlier[previous_tag] == old["sources"],
                "上次底稿的默认文案已改变")
        for locale in sorted(earlier.keys() | values.keys()):
            if locale == doc["default"]:
                continue
            rows = values.setdefault(locale, {})
            prior = earlier.get(locale, {})
            for key in sorted(rows.keys() | prior.keys()):
                before, now = old["sources"].get(key), doc["sources"].get(key)
                if before is None:
                    continue
                if key in retired or before != now or (key in rows and key in prior and rows[key] != prior[key]):
                    reason = "删除或歧义" if now is None or key in retired else "改文待复核" if before != now else "人工冲突"
                    held.append([locale, key, reason, before, now, prior.get(key), rows.pop(key, None)])
                elif key not in rows and key in prior:
                    rows[key] = prior[key]
                    inherited += 1
    table(output / "过期待核.csv", ["语言", "键", "原因", "旧原文", "新原文", "旧译文", "本次译文"], held)
    language = output / "language"
    paths = []
    for locale, rows in sorted(values.items()):
        paths.extend(save_book(language, locale, rows, modules))
    write(language / "manifest.json", compact(dict(format=1, target=doc["mod"], version=doc["version"],
                                                   defaultLanguage=doc["default"], files=sorted(paths))))
    engine("book", id=doc["mod"], dir=str(output))
    write(output / "index.json", compact(doc))
    table(output / "人工核对.csv", ["文件", "序号", "对象", "原因"], doc["manual"])
    write(output / "sources.json", compact({k: digest(v) for k, v in doc["sources"].items()}))
    table(output / "上下文.csv", ["包", "模块", "键", "状态", "来源", "段或对象", "结构位", "用途", "说话人",
                                 "行", "列", "原文", "保留的变量、标记与引用", "上下文", "候选旧键"],
          ([doc["mod"], r["module"], r["key"], r["status"], r["file"], r["owner"], r["route"], r["field"],
            r["speaker"], r["line"], r["column"], r["value"], compact(tokens[r["key"]]), r["context"],
            compact(r.get("candidates", []))] for r in slots))
    return dict(slots=len(slots), keys=len(keys), records=doc["records"], held=len(held), inherited=inherited,
                retired=len(doc.get("retired", [])), status=dict(Counter(x["status"] for x in slots)))
