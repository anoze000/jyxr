"""Shared I/O for the offline JYXR localization commands. Python 3.14, stdlib."""
import codecs
import csv
import hashlib
import json
import re
import subprocess
from pathlib import Path


def require(condition, message):
    if not condition:
        raise ValueError(message)


def unique(pairs):
    obj = {}
    for key, value in pairs:
        require(key not in obj, f"重复 JSON 属性 {key}")
        obj[key] = value
    return obj


def decode(text):
    return json.loads(text, object_pairs_hook=unique)


def encoding(raw):
    # Match the BOM detection in File.ReadAllText. Only content uses this;
    # external language books must always be strict UTF-8.
    for bom, codec in ((codecs.BOM_UTF32_LE, "utf-32-le"), (codecs.BOM_UTF32_BE, "utf-32-be"),
                       (codecs.BOM_UTF16_LE, "utf-16-le"), (codecs.BOM_UTF16_BE, "utf-16-be"),
                       (codecs.BOM_UTF8, "utf-8")):
        if raw.startswith(bom):
            return bom, codec
    return b"", "utf-8"


def content(raw):
    bom, codec = encoding(raw)
    return raw[len(bom):].decode(codec)


def read(file):
    return decode(file.read_text("utf-8-sig"))


def compact(obj):
    return json.dumps(obj, ensure_ascii=False, separators=(",", ":"))


def write(file, data):
    file.parent.mkdir(parents=True, exist_ok=True)
    with file.open("xb") as stream:
        stream.write(data if isinstance(data, bytes) else data.encode("utf-8"))


def table(file, headers, rows):
    with file.open("x", encoding="utf-8-sig", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow(headers)
        for row in rows:
            writer.writerow(["'" + x if isinstance(x, str) and x.startswith(("=", "+", "-", "@", "\t", "\r"))
                             else x for x in row])


def digest(data):
    return hashlib.sha256(data if isinstance(data, bytes) else data.encode()).hexdigest()


def separate(output, *sources):
    target = output.resolve()
    require(not output.exists() and not output.is_symlink(), f"输出目录已存在：{output}")
    for source in sources:
        if source is not None:
            require(not target.is_relative_to(source.resolve()), f"输出不能在输入内：{source}")
    return target


def child(root, name):
    require(isinstance(name, str) and name and "\\" not in name and ":" not in name and
            all(x not in ("", ".", "..") for x in name.split("/")), f"不安全的相对路径：{name}")
    p = root
    for part in name.split("/"):
        p /= part
        require(not p.is_symlink() and not p.is_junction(), f"不读取链接：{p}")
    require(p.resolve().is_relative_to(root.resolve()), f"越界：{name}")
    return p


def files(root):
    require(root.is_dir() and not root.is_symlink() and not root.is_junction(), f"需要普通目录：{root}")
    for folder, dirs, names in root.walk(on_error=lambda e: fail(str(e))):
        dirs.sort()
        entries = set(names)
        for name in dirs + sorted(names):
            path = folder / name
            require(not path.is_symlink() and not path.is_junction(), f"不读取链接：{path}")
            if name in entries:
                require(path.is_file(), f"不是普通文件：{path}")
                yield path.relative_to(root).as_posix(), path


def fail(message):
    raise ValueError(message)


class Engine:
    def __init__(self, dll):
        require(dll.is_file(), f"请先编译 Localization.csproj：{dll}")
        self.process = subprocess.Popen(["dotnet", str(dll)], stdin=subprocess.PIPE,
                                        stdout=subprocess.PIPE, encoding="utf-8")

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.process.stdin.close()
        self.process.wait()
        self.process.stdout.close()

    def __call__(self, op, **kwargs):
        print(compact(dict(op=op, **kwargs)), file=self.process.stdin, flush=True)
        line = self.process.stdout.readline()
        require(line, "JYXR 解析器意外退出")
        result = json.loads(line)
        if "error" in result:
            fail(result["error"])
        return result["result"]

    def batch(self, op, values):
        return [row for i in range(0, len(values), 1024) for row in self(op, values=values[i:i + 1024])]


def folder(tag):
    return {"zh-Hans": "simplified_chinese", "zh-Hant": "traditional_chinese"}.get(tag, tag)


def read_rows(engine, root, paths=None):
    """Read all rows, keeping duplicate and malformed locations for the report."""
    if paths is None:
        paths = [p for p, _ in files(root) if p.endswith(".yml")]
    rows, issues = {}, []
    for path in sorted(paths):
        raw = child(root, path).read_bytes().decode("utf-8-sig")
        require("\r" not in raw.replace("\r\n", ""), f"{path} 语言文件只允许 LF 或 CRLF")
        lines = re.split(r"\r?\n", raw)
        for n, entry in enumerate(engine.batch("rows", lines), 1):
            if entry is None:
                continue
            key = entry.get("key") or ""
            loc = f"{path}:{n}"
            if "error" in entry:
                issues.append((key, loc, "格式错误", entry["error"]))
            elif key in rows:
                issues.append((key, loc, "重复键", "首次定义：" + rows[key]["at"]))
            else:
                rows[key] = dict(value=entry["value"], at=loc)
    return rows, issues


def books(engine, root, mod, validate=True):
    if not root.exists():
        return None, {}
    manifest = read(child(root, "manifest.json"))
    require(manifest["format"] == 1 and manifest["target"] == mod, "语言包格式或目标不符")
    found = {p for p, _ in files(root) if p.lower().endswith(".yml")}
    declared = set(manifest["files"])
    require(found == declared, "分册与清单不符：" + str(sorted(found ^ declared)[:5]))
    if validate:
        engine("book", id=mod, dir=str(root.parent))
    by_tag = {}
    for path in manifest["files"]:
        tag = engine("language", tag=path.split("/")[0])
        by_tag.setdefault(tag, []).append(path)
    result = {}
    for tag, paths in by_tag.items():
        rows, issues = read_rows(engine, root, paths)
        require(not issues, str(issues[:3]))
        result[tag] = {k: r["value"] for k, r in rows.items()}
    return engine("language", tag=manifest["defaultLanguage"]), result


def public_book(engine, template):
    manifest = read(child(template, "language/manifest.json"))
    target = manifest["target"]
    default, source = books(engine, template / "language", target)
    hashes = read(child(template, "sources.json"))
    require(hashes == {k: digest(v) for k, v in source[default].items()}, "公开模板原文或指纹已变化")
    return dict(mod=target, version=manifest["version"], default=default, sources=source[default], slots=[])


def render(rows):
    return "".join(f"{key}: {compact(value)}\n" for key, value in sorted(rows.items()))


def save_book(root, tag, rows, modules):
    paths = []
    groups = {}
    for key, value in sorted(rows.items()):
        groups.setdefault(modules.get(key, "other"), {})[key] = value
    for module, group in groups.items():
        require(re.fullmatch(r"[a-z0-9_]{1,55}", module), "非法分册名")
        path = f"{folder(tag)}/{module}.yml"
        write(child(root, path), render(group))
        paths.append(path)
    return paths
