"""Build a content-free JYXR Windows runtime in a fresh directory."""
import argparse
import hashlib
import os
from pathlib import Path
import re
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[1]
HOST = Path("src/Game.Godot")
ART = ("gold.png", "jyx_icon.png", "laucher_background.jpg", "laucher_cross.png",
       "river.jpg", "stamp.png")
PROJECTS = ("Application", "Content", "Core", "Expressions", "Godot", "Presentation", "StoryDsl")


def inputs():
    """Select engine inputs by inclusion. Never walk mods, sample data or asset libraries."""
    yield from map(Path, ("Directory.Build.props", "global.json", "NuGet.Config",
                          "engine-free-rpg.slnx", "tools/ExportGame.ps1", "tools/BuildRuntime.py"))
    for project in PROJECTS:
        folder = Path("src") / ("Game." + project)
        for parent, dirs, files in os.walk(ROOT / folder):
            rel = Path(parent).relative_to(ROOT)
            dirs[:] = [d for d in dirs if d not in {"bin", "obj", ".godot", "SampleData", "assets", "android"}]
            for name in files:
                if name.endswith((".cs", ".cs.uid", ".csproj")):
                    yield rel / name
    for project in ("Content", "Core"):
        for p in (ROOT / "src" / ("Game." + project) / "Language").glob("*/*.yml"):
            yield p.relative_to(ROOT)
    yield Path("src/Game.Content/Themes/theme-catalog.json")
    for name in ("project.godot", "export_presets.cfg", "assets/default_bus_layout.tres"):
        yield HOST / name
    for name in ART:
        yield HOST / "assets/launcher_art" / name
        yield HOST / "assets/launcher_art" / (name + ".import")
    for folder, suffixes in {
        "Resources/Fonts/Bundled": (".ttf", ".otf", ".ttf.import", ".otf.import", ".txt"),
        "Resources/Legal": (".txt",),
        "assets/theme": (".tres", ".svg", ".svg.import"),
        "assets/shader": (".gdshader", ".gdshader.uid"),
        "autoload": (".tscn",),
        "scenes": (".tscn", ".gdshader", ".gdshader.uid", ".svg", ".svg.import"),
    }.items():
        for p in (ROOT / HOST / folder).rglob("*"):
            if p.name.endswith(suffixes):
                yield p.relative_to(ROOT)


def stage(dest):
    dest.mkdir()
    with (dest.parent / "inputs.sha256").open("x", encoding="utf-8") as manifest:
        for rel in sorted(inputs()):
            src = ROOT / rel
            if src.resolve(strict=True) != src:
                raise ValueError(f"Indirect input: {src}")
            out = dest / rel
            out.parent.mkdir(exist_ok=True, parents=True)
            shutil.copyfile(src, out)
            print(hashlib.sha256(out.read_bytes()).hexdigest(), rel.as_posix(), sep="  ", file=manifest)


def external_resources(repo):
    # Binary scene conversion resolves external textures too early. Keep their paths
    # in text scenes, without editor UIDs that only exist in a content checkout.
    host = repo / HOST
    pattern = re.compile(rb'(?m)^(\[ext_resource [^\r\n]*?) uid="uid://[^"]+"(?= [^\r\n]*path="res://assets/(?:art|animation|font)/)')
    for scene in host.rglob("*.tscn"):
        updated, count = pattern.subn(rb"\1", scene.read_bytes())
        if count:
            scene.write_bytes(updated)
    project = host / "project.godot"
    text = project.read_text(encoding="utf-8")
    if "[editor]" in text:
        raise ValueError("Review editor settings before overriding scene export")
    project.write_text(text + "\n[editor]\n\nexport/convert_text_resources_to_binary=false\n", encoding="utf-8")
    return project


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--work", required=True, type=Path, help="new directory for the build and output")
    parser.add_argument("--godot", required=True, type=Path, help="Godot 4.8 stable .NET editor EXE")
    parser.add_argument("--template", required=True, type=Path, help="matching windows_release_x86_64.exe")
    args = parser.parse_args()
    editor = args.godot.resolve(strict=True)
    template = args.template.resolve(strict=True)
    console = editor.with_name(editor.stem + "_console.exe").resolve(strict=True)
    work = args.work.resolve()
    if work.is_relative_to(ROOT / "src"):
        parser.error("--work must be outside src")
    work.mkdir(parents=True, exist_ok=False)
    repo = work / "engine"
    stage(repo)
    project = external_resources(repo)
    env = os.environ.copy()
    for key in ("APPDATA", "LOCALAPPDATA", "TEMP", "TMP"):
        directory = work / key
        directory.mkdir()
        env[key] = str(directory)
    env.pop("DOTNET_ROLL_FORWARD", None)

    def run(label, command):
        log = work / (label + ".log")
        print(f"{label}: {log}", flush=True)
        with log.open("xb") as stream:
            subprocess.run(command, cwd=repo, env=env, check=True, stdout=stream,
                           stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW)
        return log.read_text(encoding="utf-8", errors="replace")

    run("build", ["dotnet", "build", HOST / "engine-free-rpg.csproj", "--disable-build-servers",
                  "--nologo", "-p:NuGetAudit=false", "-v:q"])
    def import_assets(label):
        log = run(label, [console, "--headless", "--language", "en", "--path", HOST, "--import"])
        for line in log.splitlines():
            if "ERROR:" in line and line != 'ERROR: EditorSettings not instantiated yet when getting setting "export/android/shutdown_adb_on_exit".':
                raise RuntimeError(line)

    # Only enable the project theme once the cold import has generated the font and icon caches.
    configured = project.read_bytes()
    try:
        project.write_bytes(re.sub(rb"(?m)^theme/custom=.*$", b"", configured))
        import_assets("import")
    finally:
        project.write_bytes(configured)
    import_assets("reimport")
    run("export", ["pwsh", "-NoProfile", "-File", "tools/ExportGame.ps1", "-Target", "Windows",
                   "-Godot", editor, "-WindowsTemplate", template])
    runtime = work / "runtime"
    runtime.mkdir()
    exe = runtime / "JYXR.exe"
    shutil.copyfile(repo / "export/windows/金庸群侠传XR.exe", exe)
    print(f"Runtime: {exe}")
    print("SHA256:", hashlib.sha256(exe.read_bytes()).hexdigest())


if __name__ == "__main__":
    main()
