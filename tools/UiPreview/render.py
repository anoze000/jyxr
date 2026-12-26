"""JYXR development-only renderer. Run from the source checkout; see docs/ui-preview.md."""
import argparse
from contextlib import contextmanager
import hashlib
import html
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import stat
import subprocess
import sys
import tempfile
import time

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[1]
WORK = REPO.parent
GODOT = shutil.which("Godot_v4.8-stable_mono_win64_console.exe")
HOST = Path("src/Game.Godot")
STAGE = ("PreviewScene.cs", "PreviewScene.tscn", "PreviewPages.cs", "PreviewAudit.cs", "PreviewModel.cs")
SKIP = {"bin", "obj", ".git", ".godot", ".mono", "__pycache__", "artifacts", "TestResults"}


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def unique(fields):
    obj = {}
    for k, v in fields:
        if k in obj:
            raise ValueError("重复字段: " + k)
        obj[k] = v
    return obj


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique)


def write(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf8")


def files(root):
    if root.is_symlink() or root.is_junction():
        raise ValueError(str(root))
    for path in sorted(root.iterdir()):
        if path.name in SKIP:
            continue
        if path.is_symlink() or path.is_junction():
            raise ValueError("不跟随链接 " + str(path))
        if path.is_dir():
            yield from files(path)
        elif path.is_file():
            yield path


def documents(rows, base):
    if not isinstance(rows, list) or not 1 <= len(rows) <= 64:
        raise ValueError("每批需要 1～64 个对象")
    for i, row in enumerate(rows, 1):
        if not isinstance(row, dict):
            raise ValueError(f"#{i}: 需要对象")
        theme = row.get("theme")
        if theme is None:
            continue
        if not isinstance(theme, str):
            raise ValueError(f"#{i}: theme 必须是 JSON 文件名")
        path = (base / theme).resolve()
        if path.suffix.lower() != ".json" or not path.is_file() or path.stat().st_size > 1024*1024:
            raise ValueError(str(path))
        yield i, (path, row.get("page") in ("launcher", "themes"))


def install_driver(repo):
    if repo.resolve() == REPO:
        raise ValueError("禁止在开发树注入场景")
    for name in STAGE:
        origin = HERE / name if name != "PreviewModel.cs" else HERE.parent / "ThemeCheck" / name
        target = repo / HOST / name
        if target.exists() and (target.stat().st_nlink != 1 or target.resolve() != target):
            raise ValueError(str(target))
        shutil.copyfile(origin, target)


@contextmanager
def project():
    # A single temporary tree per command, shared by batch and watch revisions.
    # Never copy launcher/, user data, keys, save slots, arbitrary mods or local build caches.
    work = Path(tempfile.mkdtemp(prefix="08_构建-UiPreview-", dir=WORK)).resolve()
    repo = work / "jyxr"
    try:
        repo.mkdir()
        for name in ("global.json", "Directory.Build.props", "NuGet.Config"):
            shutil.copyfile(REPO / name, repo / name)
        for folder in ("src", "mods/jyx-original"):
            for src in files(REPO / folder):
                target = repo / src.relative_to(REPO)
                target.parent.mkdir(exist_ok=True, parents=True)
                shutil.copyfile(src, target)
        # A frozen game's optional notice is a separate ordinary text file, never the rest of mods/.
        notice = REPO / "mods/jyx-original.legal.json"
        if notice.is_file() and not notice.is_symlink() and notice.stat().st_size <= 32768:
            shutil.copyfile(notice, repo / "mods" / notice.name)
        install_driver(repo)
        yield repo
    finally:
        if work.parent != WORK or not work.name.startswith("08_构建-UiPreview-") or work.resolve() != work:
            raise RuntimeError(str(work))
        # Reject links before descent. Delete only the private copy, one path at a time.
        def clean(folder):
            for child in folder.iterdir():
                if child.is_junction() or child.is_symlink() or child.resolve() != child:
                    raise RuntimeError(str(child))
                if child.is_dir():
                    clean(child)
                else:
                    try:
                        child.unlink()
                    except PermissionError:
                        if child.stat().st_nlink != 1:
                            raise
                        child.chmod(stat.S_IWRITE)
                        child.unlink()
            folder.rmdir()
        clean(work)


def invoke(repo, log, args, timeout=180):
    env = os.environ.copy()
    for key in ("APPDATA", "LOCALAPPDATA", "TEMP", "TMP"):
        d = repo.parent / "preview-private" / key
        d.mkdir(parents=True, exist_ok=True)
        env[key] = str(d)
    with log.open("xb") as f:
        result = subprocess.run(args, cwd=repo, env=env, timeout=timeout, stdout=f, stderr=subprocess.STDOUT,
                                creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    if result.returncode:
        raise RuntimeError(f"{log} (exit {result.returncode})")


def engine(repo, godot):
    return [godot, "--language", "en", "--path", repo / HOST, "--audio-driver", "Dummy"]


def prepare(repo, godot, out, build=True):
    if build:
        # Use the installed .NET SDK and its local package cache.
        with (out / "build.log").open("xb") as log:
            subprocess.run(["dotnet", "build", "src/Game.Godot/engine-free-rpg.csproj", "-p:NuGetAudit=false",
                            "--disable-build-servers", "--nologo", "-v:q"], cwd=repo, stdout=log,
                            stderr=subprocess.STDOUT, check=True, timeout=180)
    invoke(repo, out / "import.log", engine(repo, godot) + ["--headless", "--editor", "--import"])


def theme_files(source):
    # Only data used by the page, font and media loaders is eligible.
    paths = list(files(source))
    doc = read(source / "mod.json")
    if not isinstance(doc, dict) or not isinstance(doc.get("id"), str):
        raise ValueError(f"{source}: mod.json 需要含 id 的对象")
    ident = doc["id"]
    if (doc.get("type") != "addon" or doc.get("saveImpact") != "none" or
            not re.fullmatch(r"[a-zA-Z0-9_-][a-zA-Z0-9_.-]{0,79}", ident) or ident.endswith(".") or
            ident.lower() == "jyx-original" or doc.get("packs") or doc.get("assemblies")):
        raise ValueError(f"{source}: 需要纯展示 addon，不能含 PCK 或程序集。")
    # A distributable theme may include its launcher notice and the two
    # plain text attachments. Never broaden the media whitelist for these.
    metadata = set()
    notice = source / "legal.json"
    if notice.is_file():
        if notice.is_symlink() or notice.stat().st_size > 32768:
            raise ValueError("legal.json: 需要包根的普通文件，最大 32 KiB")
        details = read(notice)
        if not isinstance(details, dict):
            raise ValueError("legal.json: 需要对象")
        metadata.add("legal.json")
        for key in ("licenseFile", "creditsFile"):
            name = details.get(key)
            if name is None:
                continue
            if (not isinstance(name, str) or not 4 < len(name) <= 96 or
                    not name.lower().endswith(".txt") or
                    not all(c.isalpha() or c.isdecimal() or c in "-_" for c in name[:-4]) or
                    re.fullmatch(r"con|prn|aux|nul|com[0-9]|lpt[0-9]", name[:-4], re.I)):
                raise ValueError(f"legal.json: {key} 只能指向包根的纯文本附件")
            item = source / name
            if item.is_symlink() or not item.is_file() or not 0 < item.stat().st_size <= 512 * 1024:
                raise ValueError(f"{name}: 缺失或超出附件限制")
            content = item.read_text(encoding="utf-8-sig")
            if not content.strip() or any(ord(c) < 32 and c not in "\r\n\t" for c in content):
                raise ValueError(f"{name}: 需要非空纯文本")
            metadata.add(name)
    for p in paths:
        rel = p.relative_to(source)
        if rel.as_posix() == "mod.json":
            continue
        if rel.as_posix() not in metadata and not (
                rel.parts[0] == "data" and p.suffix.lower() == ".json" or
                rel.parts[0] == "assets" and p.suffix.lower() in {".png",".webp",".jpg",".jpeg",".otf",".ttf"}):
            raise ValueError(f"预览不接受 {rel}")
    return ident, paths


def addon(repo, source):
    ident, payload = theme_files(source)
    dest = repo / "mods" / ident
    dest.mkdir()
    for p in payload:
        rel = p.relative_to(source)
        (dest / rel).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(p, dest / rel)
    return ident


def stage(repo, rows, base, out, addons, history):
    sources = []
    keys = dict(documents(rows, base))
    for i, key in keys.items():
        dest = out / f"{i:02}.theme.json"
        shutil.copyfile(key[0], dest)
        source = dict(index=i, source=rows[i-1]["theme"], sha256=sha(dest))
        if history and key in history:
            previous = out / f"{i:02}.previous.json"
            previous.write_bytes(history[key])
            source["previous"] = sha(previous)
        sources.append(source)
    write(out/"plan.json",rows)
    write(out/"sources.json",dict(themes=sources, addons=addons, files={
        p.relative_to(repo).as_posix(): sha(p) for name in addons for p in files(repo/"mods"/name)
    }, original=sha(repo/"mods/jyx-original/mod.json"), engine=sha(repo/HOST/".godot/mono/temp/bin/Debug/engine-free-rpg.dll")))
    return keys

def render(repo, godot, rows, base, out, addons, history=None):
    keys = stage(repo,rows,base,out,addons,history)
    token = secrets.token_hex(16)
    (repo.parent/"preview-private"/"token").write_text(token,encoding="ascii")
    log = out/"render.log"
    invoke(repo,log,engine(repo,godot)+[
        "--rendering-method","gl_compatibility","--rendering-driver","opengl3","--position","-4200,-1800",
        "--resolution","1920x1080","--fixed-fps","60","--max-fps","120","--quit-after",str(1000+len(rows)*180),
        "res://PreviewScene.tscn","--",str(repo),str(out),token,*addons],timeout=150+len(rows)*8)
    lines=log.read_text(encoding="utf-8-sig",errors="replace").splitlines()
    if lines.count("PREVIEW COMPLETE")!=1 or any("ERROR:" in s or s.startswith("FAIL ") for s in lines):
        raise RuntimeError(str(log))
    data=[read(out/f"{i+1:02}.json") for i in range(len(rows))]
    gallery(out,data)
    if history is not None:
        for key in set(history).difference(keys.values()):
            del history[key]
        for i, key in keys.items():
            if not any(f["code"] == "theme-rejected" for f in data[i-1]["findings"]):
                history[key] = (out / f"{i:02}.theme.json").read_bytes()
    return data


def gallery(out,data):
    esc=html.escape
    blocks=[]
    for i, row in enumerate(data,1):
        n=f"{i:02}"
        r=row["request"]
        title=f'{n} · {r["page"]} / {r["sample"]} · {r["locale"]} · {r["width"]} × {r["height"]}'
        layout = (row["layout"] or {}).get("theme", "原生")
        parts=[f'<section><h2>{esc(title)}</h2><p>样式：{esc(row["effective"])} · 布局：{esc(layout)} · '
               f'{esc(r["control"] or "")} {esc(r["state"])} · '
               f'<a href="{n}.json">测量与来源</a></p><a href="{n}.png"><img src="{n}.png" alt="{esc(title)}"></a>']
        for key, label in (("findings","机器定位"),("review","人工复查"),("allowed","允许的重叠")):
            entries=row[key]
            parts.append(f'<details {"open" if entries and key=="findings" else ""}><summary>{label} · {len(entries)}</summary>')
            for item in entries:
                parts.append('<p>'+esc(' / '.join(str(item[k]) for k in ('code','path','other','detail') if item.get(k)))+'</p>')
            parts.append('</details>')
        blocks.append("".join(parts)+"</section>")
    (out/"index.html").write_text("""<!doctype html><html lang="zh"><meta charset="utf-8">
<title>JYXR · 界面预览</title><meta name="viewport" content="width=device-width, initial-scale=1"><style>
body{margin:3vw auto;width:94%;background:#f4f0e5;color:#273333;font:16px/1.55 system-ui}
main{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(570px,100%),1fr));gap:1.5rem}
section{background:#fffdf8;padding:1rem;border-top:3px solid #99733d;overflow-wrap:anywhere}
h1,h2{font-family:serif;margin:0}h2{font-size:1.27rem}img{width:100%}a{color:#016862}
summary{cursor:pointer;font-weight:600}details{padding:.45rem}details:first-of-type{color:#90432b}
</style><h1>JYXR · 界面预览</h1><p>点击截图查看原图。机器定位只覆盖已测的范围，样式与可读性请结合截图复查。
<a href="sources.json">来源清单</a> · <a href="plan.json">渲染参数</a></p><main>"""+
        "".join(blocks)+"</main></html>",encoding="utf8")


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    group=parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--page")
    group.add_argument("--batch",type=Path,help="JSON array, paths relative to the plan")
    parser.add_argument("--sample")
    parser.add_argument("--locale",default="zh-Hans")
    parser.add_argument("--size",default="1920x1080")
    parser.add_argument("--theme")
    parser.add_argument("--layout")
    parser.add_argument("--control")
    parser.add_argument("--state",default="normal")
    parser.add_argument("--addon",action="append",type=Path,default=[])
    parser.add_argument("--out",type=Path,required=True)
    parser.add_argument("--godot",type=Path,default=GODOT)
    parser.add_argument("--watch",action="store_true",help="watch simple theme documents and plan, Ctrl+C to stop")
    a=parser.parse_args()
    out=a.out.resolve()
    if out.is_relative_to(REPO/"src") or out.is_relative_to(REPO/"mods") or out.is_relative_to(REPO/"tools") or (
            out.is_relative_to(WORK) and out!=WORK and out.relative_to(WORK).parts[0].startswith(("01_","02_","03_","04_","07_"))):
        parser.error("选择独立的新输出目录")
    if a.godot is None or not a.godot.is_file():
        parser.error("通过 --godot 指定 Godot 4.8 .NET 控制台可执行文件")
    godot=a.godot.resolve()
    if not (REPO / "mods/jyx-original/mod.json").is_file():
        parser.error("此预览示例需要自备已转换的 mods/jyx-original。独立启动器的构建不需要该主包。")
    def plan():
        if a.batch:
            return read(a.batch),a.batch.resolve().parent
        width,height=map(int,a.size.lower().split('x'))
        return [dict(page=a.page,sample=a.sample,locale=a.locale,width=width,height=height,
                     control=a.control,state=a.state,layout=a.layout,theme=a.theme)],Path.cwd()
    rows,base=plan()
    list(documents(rows,base))
    out.mkdir(parents=True)
    with project() as repo:
        addons=[addon(repo,p.resolve()) for p in a.addon]
        prepare(repo,godot,out)
        version=0
        previous=None
        history={} if a.watch else None
        error=None
        while True:
            try:
                rows,base=plan()
                current=(json.dumps(rows),[sha(path) for _,(path,_) in documents(rows,base)])
                if current!=previous:
                    previous=current
                    version+=1
                    target=out/f"v{version:03}" if a.watch else out
                    if a.watch:target.mkdir()
                    reports=render(repo,godot,rows,base,target,addons,history)
                    error=None
                    count=sum(len(row["findings"]) for row in reports)
                    print(target/"index.html",f"· {len(reports)} 页 · {count} 条机器定位",flush=True)
                    if not a.watch:return
            except (OSError,ValueError,RuntimeError) as e:
                if not a.watch:raise
                if str(e)!=error:
                    error=str(e)
                    print(e,file=sys.stderr,flush=True)
            time.sleep(.8)


if __name__=="__main__":
    try:
        main()
    except KeyboardInterrupt:
        pass
