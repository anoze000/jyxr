"""Reversible lexical edits. No source backup is used to recover story or data files."""
from collections import defaultdict
import re
from common import books, child, compact, content, decode, digest, encoding, files, read, require, table, write
from extract import scan
from revision import identity


def capability(text):
    obj = decode(text)
    cap = {"id": "text.languages", "minVersion": "1.1"}
    if "capabilities" not in obj:
        return [(text.rindex("}"), "", ', "capabilities":[' + compact(cap) + "]", "text.languages")]
    caps = obj["capabilities"]
    require(isinstance(caps, list), "capabilities 必须是数组")
    for entry in caps:
        if entry["id"] == "text.languages":
            require(not entry.get("optional") and tuple(map(int, entry["minVersion"].split("."))) >= (1, 1),
                    "已有 text.languages 需由作者确认必选 1.1")
            return []
    match = list(re.finditer(r'"capabilities"\s*:\s*\[', text))
    require(len(match) == 1, "无法唯一定位 capabilities")
    return [(match[0].end(), "", compact(cap) + ("," if caps else ""), "text.languages")]


def edits(text, slots):
    result = []
    for r in slots:
        mode, key = r["mode"], r["key"]
        if mode == "ref":
            continue
        start, end = r["start"], r["end"]
        before = text[start:end]
        if mode in ("template", "short"):
            after = before + ', "languageKey":' + compact(key)
            if mode == "short":
                after = '{"text":' + after + "}"
        elif mode in ("data", "label"):
            label = mode == "label"
            source = compact(r["value"]) if label else before
            after = '{"$loc":' + compact(key) + ',"source":' + source + "}"
            if label:
                after = before + ', "displayName": ' + after
        else:
            after = "@loc(" + key + ")"
        result.append((start, before, after, key))
    return result


def transform(raw, slots, manifest=False, listing=None):
    bom, codec = encoding(raw)
    text = content(raw)
    patches = capability(text) if manifest else edits(text, slots)
    if manifest and listing:
        obj = decode(text)
        for field, key in listing.items():
            if field + "Key" not in obj:
                patches.append((text.rindex("}"), "", ", " + compact(field + "Key") + ":" + compact(key), key))
    chunks, inverse, pos, shift = [], [], 0, 0
    for at, before, after, key in sorted(patches):
        require(pos <= at <= len(text) and text.startswith(before, at), f"{key} 偏移 {at} 不一致")
        chunks.extend((text[pos:at], after))
        inverse.append([at + shift, after, before, key])
        shift += len(after) - len(before)
        pos = at + len(before)
    chunks.append(text[pos:])
    return bom + "".join(chunks).encode(codec), inverse


def undo(raw, inverse, file):
    bom, codec = encoding(raw)
    text = content(raw)
    chunks, pos = [], 0
    for at, expected, original, key in inverse:
        require(pos <= at <= len(text) and text.startswith(expected, at), f"{file} 偏移 {at} 绑定 {key} 已改动")
        chunks.extend((text[pos:at], original))
        pos = at + len(expected)
    chunks.append(text[pos:])
    return bom + "".join(chunks).encode(codec)


def compare(doc, fresh, converted):
    require(doc["structure"] == fresh["structure"], "解析结构差异：" + str(
        [p for p, h in doc["structure"].items() if fresh["structure"].get(p) != h][:5]))
    def order(rows):
        return sorted(rows, key=lambda r: (*identity(r), r["value"]))
    for a, b in zip(order(doc["slots"]), order(fresh["slots"]), strict=True):
        require(identity(a) == identity(b) and a["value"] == b["value"] and
                (not converted or a["key"] == b["key"]), "位置或绑定变化：" + str(identity(a)))


def convert(engine, source, workspace, output):
    doc = read(workspace / "index.json")
    tag, values = books(engine, workspace / "language", doc["mod"])
    require(tag == doc["default"] and values[tag] == doc["sources"], "转换前默认文案或键已变化，请重新提取")
    group = defaultdict(list)
    for r in doc["slots"]:
        group[r["file"]].append(r)
    package = output / "package"
    diff, inverse, hashes, old_books = [], {}, {}, {}
    for path, file in files(source):
        raw = file.read_bytes()
        require(digest(raw) == doc["hashes"].get(path), f"与提取时输入不符：{path}")
        if path.startswith("language/") and (path.endswith(".yml") or path == "language/manifest.json"):
            # Preserve authored formatting of pre-existing language books, including comments.
            write(child(output / "prior", path), raw)
            old_books[path] = digest(raw)
            continue
        data = raw
        if path == "mod.json" or path in group:
            data, changes = transform(raw, group[path], path == "mod.json", doc.get("listing"))
            require(undo(data, changes, path) == raw, f"预逆转不一致：{path}")
            if changes:
                inverse[path] = changes
        write(child(package, path), data)
        hashes[path] = digest(data)
    require(doc["hashes"].keys() == hashes.keys() | old_books.keys(), "提取后有文件缺少")
    for path, file in files(workspace / "language"):
        if path != "manifest.json" and not path.endswith(".yml"):
            continue
        name = "language/" + path
        raw = file.read_bytes()
        write(child(package, name), raw)
        hashes[name] = digest(raw)
    fresh, _ = scan(engine, package, tag)
    compare(doc, fresh, True)
    listing = read(package / "mod.json")
    for field, key in doc.get("listing", {}).items():
        require(listing.get(field + "Key") == key and listing.get(field) == values[tag][key],
                "启动器展示键与默认原值不符：" + field)
    for path in sorted(set(hashes) | set(doc["hashes"])):
        diff.append([path, doc["encodings"].get(path, ""), len(inverse.get(path, [])),
                     doc["hashes"].get(path, ""), hashes.get(path, "")])
    table(output / "转换差异.csv", ["路径", "原始编码", "词法修改数", "原件SHA256", "副本SHA256"], diff)
    write(output / "reverse.json", compact(dict(hashes=hashes, inverse=inverse, prior=old_books,
          original=doc["hashes"], structure=doc["structure"], default=tag, records=doc["records"])))
    return dict(files=len(hashes), changed=len(inverse), lexical=sum(map(len, inverse.values())),
                structure=len(fresh["structure"]), records=fresh["records"])


def restore(engine, converted, output):
    ledger = read(converted / "reverse.json")
    package = converted / "package"
    actual = {p for p, _ in files(package)}
    require(actual == ledger["hashes"].keys(), "文件增删：" + str(sorted(actual ^ ledger["hashes"].keys())[:5]))
    report, restored = [], output / "package"
    errors = []
    for path in sorted(actual | ledger["prior"].keys()):
        original = ledger["original"].get(path)
        try:
            if path in actual:
                raw = child(package, path).read_bytes()
                changes = ledger["inverse"].get(path)
                data = undo(raw, changes, path) if changes else raw
                require(digest(raw) == ledger["hashes"][path], "转换后文件发生变化，请保留编辑并重新提取")
            if path in ledger["prior"]:
                data = child(converted / "prior", path).read_bytes()
            if original is None:
                report.append([path, "生成文件，原件无此项", "", ""])
                continue
            result = digest(data)
            require(original == result, "原件字节校验失败")
            write(child(restored, path), data)
            report.append([path, "逐字节一致", original, result])
        except ValueError as error:
            errors.append(f"{path}：{error}")
            report.append([path, str(error), original, ""])
    output.mkdir(parents=True, exist_ok=True)
    table(output / "还原差异.csv", ["路径", "结果", "原件SHA256", "逆转SHA256"], report)
    require(not errors, "；".join(errors[:5]))
    fresh, _ = scan(engine, restored, ledger["default"], updating=True)
    require(fresh["hashes"] == ledger["original"] and fresh["structure"] == ledger["structure"] and
            fresh["records"] == ledger["records"], "还原后的文件集合、字节或解析结构不一致")
    return dict(identical=len(fresh["hashes"]), structure=len(fresh["structure"]), records=fresh["records"])
