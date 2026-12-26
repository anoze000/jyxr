"""Author-side distribution. Only the engine handles private key material and decryption."""
from contextlib import contextmanager
import hashlib
from pathlib import Path
import re
import tempfile

from common import (public_book, child, compact, digest, files, folder, read, read_rows,
                    render, require, separate, write)


def identifier(value):
    require(isinstance(value, str) and re.fullmatch(r"[a-zA-Z0-9_-][a-zA-Z0-9_.-]{0,95}", value)
            and not value.endswith(".") and not re.match(r"(?i)^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\.|$)", value),
            "需要可用作目录名的稳定包 ID")
    return value


@contextmanager
def stage(output, parent=None):
    parent = parent or output.parent
    parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".jyxr-lang-", dir=parent) as temporary:
        candidate = Path(temporary) / "candidate"
        candidate.mkdir()
        yield candidate
        require(not output.exists() and not output.is_symlink(), f"目标已存在：{output}")
        candidate.rename(output)


def keygen(engine, provider, keys):
    require(not keys.is_symlink() and not keys.is_junction(), "请选择独立的密钥目录")
    return engine("distribution", action="keygen", id=identifier(provider), keys=str(keys.resolve()))


def template(engine, workspace, allow, output):
    """Reconstruct a public subset, never copy comments, raw source paths or the private index."""
    doc = read(child(workspace, "index.json"))
    selection = read(allow)
    require(isinstance(selection, dict) and selection, "需要逐键公开清单，禁止默认公开全书")
    selected = {}
    for key, note in selection.items():
        require(key in doc["sources"] and isinstance(note, str) and len(note) <= 1024, "无效公开条目：" + key)
        selected[key] = doc["sources"][key]
    tag = engine("language", tag=doc["default"])
    path = folder(tag) + "/public.yml"
    with stage(output) as candidate:
        write(candidate / "language" / path, render(selected))
        write(candidate / "language/manifest.json", compact(dict(format=1, target=doc["mod"],
              version=doc["version"], defaultLanguage=tag, files=[path])))
        write(candidate / "context.json", compact(selection))
        write(candidate / "sources.json", compact({k: digest(v) for k, v in selected.items()}))
        engine("book", id=doc["mod"], dir=str(candidate))
    return dict(target=doc["mod"], version=doc["version"], public=len(selected))


def addon(engine, template, translated, output, provider, name, version, tag):
    """Create an independent, editable translation from a public subset without a game copy."""
    provider = identifier(provider)
    doc = public_book(engine, template)
    target, target_version, default = doc["mod"], doc["version"], doc["default"]
    hashes = {k: digest(v) for k, v in doc["sources"].items()}
    locale = engine("language", tag=tag)
    rows, errors = read_rows(engine, translated)
    require(rows and not errors, "译文为空或格式错误：" + str(errors[:3]))
    missing = rows.keys() - hashes.keys()
    require(not missing, "未获公开的键：" + str(sorted(missing)[:5]))
    path = folder(locale) + "/translation.yml"
    with stage(output) as candidate:
        write(candidate / "mod.json", compact(dict(id=provider, name=name, version=version, type="addon",
              saveImpact="none", dependencies=[target], dependencyVersions={target: target_version},
              capabilities=[dict(id="text.translation", minVersion="1.0")])))
        write(candidate / "language/manifest.json", compact(dict(format=1, target=target, version=version,
              defaultLanguage=default, files=[path])))
        write(candidate / "language/sources.json", compact({k: hashes[k] for k in rows}))
        write(candidate / "language" / path, render({k: row["value"] for k, row in rows.items()}))
        result = engine("distribution", action="validate", dir=str(candidate), template=str(template))
    return result


def fingerprints(source):
    def sha(file):
        with file.open("rb") as stream:
            return hashlib.file_digest(stream, "sha256").digest()
    marks = {"mod.json": sha(child(source, "mod.json"))}
    for rel, file in files(child(source, "language")):
        require(rel in ("manifest.json", "sources.json", "book.jyl") or rel.endswith(".yml"),
                "语言目录夹带未声明材料：" + rel)
        marks["language/" + rel] = sha(file)
    return marks


def copy_language(source, candidate, marks):
    for rel, expected in marks.items():
        if rel == "mod.json":
            continue
        raw = child(source, rel).read_bytes()
        require(hashlib.sha256(raw).digest() == expected, "复制期间语言文件已变化：" + rel)
        write(child(candidate, rel), raw)


def publish(engine, source, output, format, template=None, target=None, keys=None):
    require(format != "encrypted" or keys is not None, "加密发布必须指定独立 --keys 目录")
    if keys:
        require(not keys.resolve().is_relative_to(source.resolve()), "密钥不能置于发布来源内")
    require(not (source / "language/book.jyl").exists(), "需要明文发布来源")
    marks = fingerprints(source)
    args = dict(template=str(template) if template else None, target=str(target) if target else None,
                keys=str(keys.resolve()) if keys else None)
    with stage(output) as candidate:
        bundle = candidate / "language/book.jyl"
        bundle.parent.mkdir()
        result = engine("distribution", action="publish", dir=str(source), format=format,
                        output=str(bundle), **args)
        if format == "plain":
            copy_language(source, candidate, marks)
        if result["translation"]:
            write(candidate / "mod.json", child(source, "mod.json").read_bytes())
        # Content authors receive a language-only overlay. Re-read it against the
        # original manifest so no other part of the content package enters output.
        checked = engine("distribution", action="validate", dir=str(candidate),
                         owner=None if result["translation"] else str(source), **args)
        require(fingerprints(source) == marks and checked["entries"] == result["entries"] and
                not checked["stale"], "来源变化或发布件回读不一致")
    return checked


def install(engine, source, root):
    """Validate before installation. No overwrite, no automatic enable, no plaintext extraction."""
    require(root.is_dir() and not root.is_symlink() and not root.is_junction(), "请选择游戏根目录")
    mods = child(root, "mods")
    require(mods.is_dir(), "游戏根目录缺少 mods")
    keys = child(root, "launcher/language-keys")
    require(not source.is_symlink() and not source.is_junction(), "译包来源不能为链接")
    manifest = child(source, "mod.json")
    provider = identifier(read(manifest)["id"])
    dest = separate(mods / provider, source)
    require(not source.resolve().is_relative_to(mods.resolve()), "请从 mods 之外的发布目录导入")
    args = dict(action="install", keys=str(keys), root=str(root))
    marks = fingerprints(source)
    checked = engine("distribution", dir=str(source), **args)
    require(checked["translation"], "只允许导入独立译包")
    with stage(dest, root) as candidate:
        write(candidate / "mod.json", manifest.read_bytes())
        copy_language(source, candidate, marks)
        actual = engine("distribution", dir=str(candidate), **args)
        require(actual == checked and actual["id"] == provider and
                fingerprints(candidate) == marks == fingerprints(source), "导入期间译包发生变化")
    return actual


def commands(subs, command):
    p = subs.add_parser("keygen", help="为提供包生成一次性授权材料，不覆盖现有密钥")
    p.add_argument("provider")
    p.add_argument("keys", type=Path)
    command("template", "仅导出白名单键和作者批准的说明", "workspace", "allow")
    p = command("addon", "由公开模板和单语译文制作独立译包", "template", "translated")
    for name in ("provider", "name", "version", "tag"):
        p.add_argument("--" + name, required=True)
    p = command("publish", "发布明文、打包或加密语言目录", "source")
    p.add_argument("--format", choices=["plain", "packed", "encrypted"], default="plain")
    p.add_argument("--keys", type=Path)
    reference = p.add_mutually_exclusive_group()
    reference.add_argument("--template", type=Path)
    reference.add_argument("--target", type=Path)
    p = subs.add_parser("install", help="校验后安装独立译包，保留原作和当前组合")
    p.add_argument("source", type=Path)
    p.add_argument("root", type=Path)
    return dict(keygen=keygen, template=template, addon=addon, publish=publish, install=install)
