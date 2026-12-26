"""Stable IDs and conservative reconciliation. Never guess a translation by line number."""
from collections import defaultdict
import re
from common import compact, digest, read, read_rows, render, require, table, write


def identity(row):
    return tuple(row[k] for k in ("file", "owner", "route", "field"))


def assign(doc, old=None):
    rows = doc["slots"]
    past = (old or {}).get("slots", [])
    require(old is None or (old["mod"], old["default"]) == (doc["mod"], doc["default"]),
            "不能跨包或跨源语言续键")
    reserved = set((old or {}).get("reserved", [])) | set(doc["sources"]) | set((old or {}).get("sources", {}))
    previous = defaultdict(list)
    for i, r in enumerate(past):
        previous[r["key"]].append(i)
        reserved.add(r["key"])
    pending, remaining = set(range(len(rows))), set(range(len(past)))

    def bind(i, key, status):
        row = rows[i]
        row.update(key=key, status=status)
        pending.remove(i)
        remaining.difference_update(previous.get(key, ()))
        reserved.add(key)

    for i, r in enumerate(rows):
        if r["key"]:
            key = r["key"]
            require(doc["sources"].get(key) == r["value"], f"{key} 的默认源文不一致")
            before = (old or {}).get("sources", {}).get(key)
            bind(i, key, "改文待复核" if before is not None and before != r["value"] else "显式")
    if old:
        def unique(signature, status):
            candidates, incoming = defaultdict(list), defaultdict(list)
            for idx in remaining:
                if (s := signature(past[idx])) is not None:
                    candidates[s].append(idx)
            for idx in pending:
                if (s := signature(rows[idx])) is not None:
                    incoming[s].append(idx)
            for sig, targets in incoming.items():
                refs = candidates.get(sig, [])
                if len(refs) == len(targets) == 1 and refs[0] in remaining:
                    oldrow = past[refs[0]]
                    if len(previous[oldrow["key"]]) != 1:
                        continue
                    row = rows[targets[0]]
                    reason = status
                    if row["value"] != oldrow["value"]:
                        reason = "改文待复核"
                    elif identity(row) != identity(oldrow):
                        reason = "移动"
                    bind(targets[0], oldrow["key"], reason)

        # Unchanged files include identical sentences in distinct, unchanged branches.
        same = {p for p, h in doc["hashes"].items() if old["hashes"].get(p) == h}
        unique(lambda r: identity(r) if r["file"] in same else None, "保留")
        unique(lambda r: (r["section"], *identity(r)) if "section" in r else None, "保留")
        unique(lambda r: (r["section"], *identity(r)[1:]) if "section" in r else None, "移动")
        # Never identify an anonymous array element by its ordinal alone.
        unique(lambda r: (r["module"], r["owner"], r["route"], r["field"])
               if "pointer" in r and r["owner"].startswith("@") and not re.search(r"/\d+(?:/|$)", r["route"])
               else None, "保留")

        def family(r):
            field = re.sub(r"(?<=\.label\.)\d+$", "*", r["field"])
            return (r["owner"], field, r["speaker"], r["module"] if "pointer" in r else "story")

        def exact(r):
            return (*family(r), r["value"])

        unique(lambda r: (r["file"], exact(r)), "保留")
        unique(exact, "移动")
        # A single changed slot inside a known section is reviewable; no silent reuse.
        def changed(r):
            # Separate insertion and deletion at different positions cannot prove a revision.
            return (*family(r), r["route"])

        def single_change(r):
            if "pointer" in r:
                return None
            return r["file"], changed(r)

        old_count, new_count = defaultdict(int), defaultdict(int)
        for i in remaining:
            old_count[family(past[i])] += 1
        for i in pending:
            new_count[family(rows[i])] += 1
        unique(lambda r: single_change(r) if old_count[family(r)] == new_count[family(r)] == 1 else None,
               "改文待复核")
        leftovers = defaultdict(list)
        for j in sorted(remaining):
            leftovers[family(past[j])].append(past[j]["key"])
        for i in pending:
            if options := leftovers.get(family(rows[i])):
                rows[i]["candidates"] = options
        doc["retired"] = sorted({past[i]["key"] for i in remaining})
        # A removed explicit binding may still have a default row left in the book.
        # Keep the author-owned row but exclude it from automatic translation reuse.
        for key in doc["retired"]:
            if key in doc["sources"]:
                doc["manual"].append(["language", "", key, "已移除绑定，仍有默认行；核对是否被其他模板引用"])
    for i in sorted(pending):
        row = rows[i]
        prefix = row["module"] + "." + re.sub("[^a-z0-9_]", "_", row["field"].lower())[:40] + "_"
        base = prefix + digest(compact([doc["mod"], *identity(row)]))[:16]
        key, n = base, 1
        while key in reserved:
            n += 1
            key = base + "_" + str(n)
        bind(i, key, "歧义待确认" if "candidates" in row else "新增")
    for row in rows:
        key = row["key"]
        require(doc["sources"].setdefault(key, row["value"]) == row["value"], "同键多源：" + key)
    doc["reserved"] = sorted(reserved)


def translation(engine, path):
    rows, issues = read_rows(engine, path)
    require(not issues, str(issues[:3]))
    return {key: r["value"] for key, r in rows.items()}


def merge(engine, before, after, base, left, right, output):
    old, new = read(before / "index.json"), read(after / "index.json")
    require((old["mod"], old["default"]) == (new["mod"], new["default"]), "合并目标或源语言不符")
    require(new.get("previous") == digest((before / "index.json").read_bytes()) or old == new,
            "新版并非由指定底稿续键")
    b, l, r = (translation(engine, x) for x in (base, left, right))
    dst, report, archive = {}, [], {}
    ambiguous = {x["key"]: x["candidates"] for x in new["slots"] if "candidates" in x}
    possible = {k for keys in ambiguous.values() for k in keys}
    stamps = {}
    retired = set(new.get("retired", []))
    for key in sorted(set(old["sources"]) | set(new["sources"]) | set(b) | set(l) | set(r)):
        src, now = old["sources"].get(key), new["sources"].get(key)
        a, x, y = b.get(key), l.get(key), r.get(key)
        conflict = x != y and x != a and y != a
        choice = y if x == a else x
        if key in possible or key in ambiguous:
            status = "歧义"
        elif now is None or key in retired:
            status = "删除" if src is not None else "未知键"
        elif src is None:
            status = "新增"
        elif now != src:
            status = "改文待复核"
        elif conflict:
            status = "人工冲突"
        elif choice is None:
            status = "译文删除" if a is not None else "缺译"
        else:
            status = "保留" if choice == a else "采纳单方或一致修改"
            dst[key] = choice
            stamps[key] = digest(now)
        if key not in dst or conflict:
            archive[key] = dict(status=status, old=src, new=now, base=a, left=x, right=y,
                                conflict=conflict, candidates=ambiguous.get(key, []))
        report.append([key, status, "人工冲突" if conflict else "", src, now, a, x, y,
                       compact(ambiguous.get(key, []))])
    bad = []
    pairs = [[v, new["sources"][k]] for k, v in dst.items()]
    for key, valid in zip(list(dst), engine.batch("validate", pairs), strict=True):
        if not valid:
            bad.append(key)
            archive[key] = dict(status="保护标记不符", old=old["sources"][key], new=new["sources"][key],
                                base=b.get(key), left=l.get(key), right=r.get(key), conflict=False)
            del dst[key], stamps[key]
    if bad:
        rejected = set(bad)
        for row in report:
            if row[0] in rejected:
                row[1] = "保护标记不符"
    output.mkdir(parents=True)
    write(output / "merged.yml", render(dst))
    write(output / "sources.json", compact(stamps))
    write(output / "review.json", compact(archive))
    table(output / "合并.csv", ["键", "处置", "并发", "旧原文", "新原文", "底稿", "甲", "乙", "候选旧键"], report)
    return dict(merged=len(dst), review=len(archive), invalid=len(bad),
                conflicts=sum(x["conflict"] for x in archive.values()))
