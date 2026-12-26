"""Display slots and protected structure; offsets are Unicode indexes in decoded text."""
from bisect import bisect_right
from collections import Counter
import re
from pathlib import Path
from common import compact, decode, digest, require

TEXT = {
    "characters": {"name"}, "grow-templates": {"name"}, "game-tips": {"text"},
    "shops": {"name"}, "item-tags": {"name"}, "legend-skills": {"name"},
    "battles": {"name", "randomParticipants.name"},
    "maps": {"name", "description", "locations.name", "locations.description", "locations.events.description"},
    "sects": {"name", "description", "primaryFocus", "signatureSkillNames", "masterNames", "traitTags"},
    "towers": {"name", "description", "stages.name"},
    "special-skills": {"name", "description", "speech.lines"},
    "scoped-battle-effects": set(), "resources": set(),
    **{s: {"name", "description"} for s in ("items", "buffs", "talents")},
    **{s: {"name", "description", "formSkills.name", "formSkills.description"}
       for s in ("external-skills", "internal-skills")},
}
FEEDBACK = {"speech", "skipReason", "floatText", "text", "speechLines", "speech.lines",
            "carefulSpeech.lines", "smartSpeech.lines", "skillSpeechLines", "internalSkillSpeechLines"}
STRING = re.compile(r'"(?:[^"\\]|\\.)*"')
LEXEME = re.compile(STRING.pattern + r"|//[^\r\n]*|/\*[\s\S]*?\*/")
COLON = re.compile(r"\s*:")
REFERENCE = re.compile(r"@loc\((?:([^():]+):)?([a-z][a-z0-9_]*(?:\.[a-z0-9_]+)*)\)")


def module(path):
    stem = Path(path).stem.lower()
    base = re.sub("[^a-z0-9_]", "_", stem)[:36]
    if not base.strip("_"):
        base = digest(stem)[:12]
    return ("story_" if path.endswith(".story") else "map_" if "/maps/" in path else "data_") + base


def pointer(parts):
    return "".join("/" + str(p).replace("~", "~0").replace("/", "~1") for p in parts)


def visible(kind, schema, owners):
    if schema in TEXT[kind]:
        return True
    if kind == "resources" and schema == "value":
        return owners[-1].get("group") in ("人物", "nick", "ItemTrigger")
    if kind not in ("external-skills", "internal-skills", "items", "buffs", "talents",
                    "scoped-battle-effects"):
        return False
    prefix = "affixes.effect." if kind in ("internal-skills", "external-skills") else "affixes."
    if schema == prefix + "description":
        return owners[-1].get("type") == "grant_model"
    head = prefix + "effects.parameters."
    return schema.startswith(head) and schema[len(head):] in FEEDBACK and any(
        obj.get("type") == "custom" for obj in owners)


def definition_text(text):
    # Match complete JSON strings before looking for comments. Preserve offsets
    # even if a comment contains fake property names or an entire JSON record.
    if "//" in text or "/*" in text:
        text = LEXEME.sub(lambda m: m[0] if m[0][0] == '"' else
                          re.sub(r"[^\r\n]", " ", m[0]), text)
    if re.search(r",\s*[\]}]", text):
        text = re.sub(STRING.pattern + r"|,(?=\s*[\]}])",
                      lambda m: " " if m[0] == "," else m[0], text)
    return text


def data_slots(path, text, manual):
    kind = "maps" if path.startswith("data/maps/") else Path(path).stem
    template = kind in ("reading-texts", "text-templates")
    if kind not in TEXT and not template:
        return [], digest(text)
    if not template:
        text = definition_text(text)
    doc = decode(text)
    if template:
        for i, item in enumerate(doc):
            if kind == "reading-texts" and item.get("locales"):
                manual.append([path, i, item["id"], "整套内联译文：保留原片段与语言键，需同时核对各语种结构"])
    rows = []
    tokens = iter(m for m in STRING.finditer(text) if not COLON.match(text, m.end()))
    starts = [0] + [m.end() for m in re.finditer(r"\r\n|\n|\r", text)]

    def walk(obj, loc, route, owners):
        if isinstance(obj, list):
            for i, value in enumerate(obj):
                ident = "@" + value["id"] if isinstance(value, dict) and isinstance(value.get("id"), str) else i
                walk(value, loc + (i,), route + (ident,), owners)
        elif isinstance(obj, dict):
            if "$loc" in obj:
                require(set(obj) == {"$loc", "source"} and all(isinstance(x, str) for x in obj.values()),
                        path + pointer(loc) + "：无效 $loc")
            for name, value in obj.items():
                walk(value, loc + (name,), route + (name,), owners + (obj,))
        elif isinstance(obj, str):
            token = next(tokens)
            at = path + pointer(loc)
            require(decode(token[0]) == obj, "JSON 词法错位：" + at)
            if not owners:
                return
            parent = owners[-1]
            if template:
                if not obj.strip() or "locales" in loc:
                    return
                root = owners[0]
                short = isinstance(loc[-1], int)
                if kind == "reading-texts":
                    if root.get("locales") or loc[1] != "parts":
                        return
                    if short:
                        if loc[-2] not in ("then", "else", "parts"):
                            return
                    elif loc[-1] not in ("text", "translate") or loc[-3] not in ("then", "else", "parts"):
                        return
                    field = "translate" if loc[-1] == "translate" else "text"
                    semantic = route[1:] if short else route[1:-1]
                    owner = str(route[0])
                else:
                    if loc[1:] != ("text",):
                        return
                    owner, semantic, field = "@" + root["slot"] + ":" + root["id"], (), "text"
                key = "" if short else parent.get("languageKey", "")
                line = bisect_right(starts, token.start())
                rows.append(dict(file=path, module=module(path), owner=owner, route=pointer(semantic + (field,)),
                                 field=field, pointer=pointer(loc), speaker="", line=line,
                                 column=token.start() - starts[line - 1] + 1, start=token.start(), end=token.end(),
                                 value=obj, key=key, mode="ref" if key else "short" if short else "template",
                                 context=pointer(route)))
                return
            key = parent.get("$loc", "")
            if key and loc[-1] == "$loc":
                return
            where = loc[:-1] if key else loc
            semantic = route[:-1] if key else route
            parents = owners[:-1] if key else owners
            schema = ".".join(p for p in where if isinstance(p, str))
            add = False
            value = obj
            if schema in ("locations.displayName", "displayName") and key:
                require((kind == "maps" and schema == "locations.displayName" or
                         kind == "resources" and parents[-1].get("group") == "nick"), "派生位置错误：" + at)
            elif not visible(kind, schema, parents):
                require(not key, "非显示字段使用 $loc：" + at)
                if "displayName" in parent or not obj.strip():
                    return
                if kind == "maps" and schema == "locations.id" and parent.get("name") is None:
                    schema = "locations.displayName"
                elif kind == "resources" and schema == "id" and parent.get("group") == "nick" and obj.startswith("nick."):
                    schema, value = "displayName", obj[5:]
                else:
                    return
                add = True
                semantic = route[:-1] + ("displayName",)
            if not value.strip() or (not key and value.startswith("@text(")):
                return
            line = bisect_right(starts, token.start())
            rows.append(dict(file=path, module=module(path), owner=str(semantic[0]), route=pointer(semantic[1:]),
                             field=schema, pointer=pointer(where), speaker="", line=line,
                             column=token.start() - starts[line - 1] + 1, start=token.start(), end=token.end(),
                             value=value, key=key, mode="ref" if key else "label" if add else "data",
                             context=pointer(semantic)))

    initial = ("@" + doc["id"],) if isinstance(doc, dict) and isinstance(doc.get("id"), str) else ()
    walk(doc, (), initial, ())
    require(next(tokens, None) is None, "JSON 词法有多余字符串：" + path)
    return rows, digest(compact(sorted((r["owner"], r["route"], r["field"], r["value"]) for r in rows)))


def characters(doc):
    def plain(x):
        return x.get("source") if isinstance(x, dict) else x
    if isinstance(doc, dict):
        doc = [doc]
    ids = {r["id"] for r in doc}
    names = Counter(plain(r.get("name")) for r in doc)
    return ids | {name for name, n in names.items() if n == 1}


def story_slots(engine, path, text, people, default, mod):
    entries = engine("story", file=path, text=text)
    starts = [0] + [m.end() for m in re.finditer(r"\r\n|\r|\n", text)]
    slots, structure = [], []
    for entry in entries:
        field, value = entry["field"], entry["value"]
        row = [entry["segment"], entry["route"], field, entry["line"]]
        structure.append(row)
        if field not in ("dialogue", "prompt", "option", "speaker") and not field.startswith("arg."):
            row.append(value)
            continue
        number, column = entry["line"], entry["column"]
        line = text[starts[number - 1]:starts[number] if number < len(starts) else len(text)].encode("utf-16-le")
        a = (column - 1) * 2
        b = a + entry["length"] * 2
        start = starts[number - 1] + len(line[:a].decode("utf-16-le"))
        end = start + len(line[a:b].decode("utf-16-le"))
        mode, key = "story", ""
        if field == "speaker":
            identity, sep, suffix = value.partition("@loc(")
            row.append(identity)
            if not sep and (value in people or value.startswith(("$", "@text("))):
                continue
            if sep:
                value = sep + suffix
            else:
                start, mode = end, "speaker"
        if value.startswith("@loc("):
            match = REFERENCE.fullmatch(value)
            require(match, f"{path}:{number} 非法引用 {value}")
            target, key = match.groups()
            if target and target != mod:
                row.append(value)
                continue
            require(key in default, f"{path}:{number} 缺少默认键 {key}")
            value, mode = default[key], "ref"
        elif not value.strip() or value.startswith(("@text(", "@option(")):
            row.append(value)
            continue
        slots.append(dict(file=path, module=module(path), owner=entry["segment"], route=entry["route"],
                          field=field, speaker=entry["speaker"].split("@loc(")[0], line=number,
                          column=column, start=start, end=end, value=value, key=key, mode=mode,
                          context=entry["guard"].split("@loc(")[0] if field == "speaker" else entry["guard"]))
    # Include every non-display character, including command arguments, styles,
    # return keys, suffix conditions, comments, whitespace and newline spelling.
    masked, pos = [], 0
    for slot in sorted(slots, key=lambda r: r["start"]):
        a, b = slot["start"], slot["end"]
        if slot["field"] == "speaker" and slot["mode"] == "ref":
            a += text[a:b].index("@loc(")
        require(pos <= a, path + " 显示位置重叠")
        masked.extend((text[pos:a], "<display>"))
        pos = b
    masked.append(text[pos:])
    # Moving an entire unchanged segment retains its repeated lines. A change
    # inside the segment still needs an unambiguous match or human review.
    heads = [(r["segment"], starts[r["line"] - 1]) for r in entries if r["field"] == "segment"]
    segments = {name: digest(text[a:b].rstrip()) for (name, a), (_, b) in
                zip(heads, heads[1:] + [("", len(text))])}
    for slot in slots:
        slot["section"] = segments[slot["owner"]]
    return slots, digest(compact([structure, "".join(masked)])), len(entries)
