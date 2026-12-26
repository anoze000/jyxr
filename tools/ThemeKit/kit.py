"""Materialize the editable River Folio example or pack a data-only theme for JYXR."""
import argparse
from pathlib import Path
import shutil
import sys
import zipfile

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "UiPreview"))
import render


def create(folder):
    repo = HERE.parents[1]
    brush = repo / "src/Game.Godot/Resources/Fonts/Bundled/Brush"
    face = brush / "MaShanZheng-Regular.ttf"
    if render.sha(face) != "6d2546bb189c732a8ca29af9e22457b152387d158aa459e4ac2ce1e51788b7fb":
        raise ValueError("示例字体与授权来源不一致，请核对 Brush/NOTICE.txt")
    if folder.exists():
        raise ValueError("请选择新目录，已存在的工程不会被覆盖")
    shutil.copytree(HERE / "tingyue", folder)
    fonts = folder / "assets/fonts"
    fonts.mkdir(parents=True)
    shutil.copyfile(face, fonts / face.name)
    shutil.copyfile(repo / "LICENSE", folder / "LICENSE.txt")
    credits = [p.read_text(encoding="utf-8-sig") for p in (brush / "NOTICE.txt", brush / "OFL.txt")]
    credits += ["PNG lettering only (no Kai font file included):",
                (brush.parent / "Kai/NOTICE.txt").read_text(encoding="utf-8-sig")]
    (folder / "FONTS.txt").write_bytes("\n\n".join(credits).encode("utf-8"))
    render.theme_files(folder)
    print(folder)


def pack(folder, target):
    if target.suffix.lower() != ".zip" or target.is_relative_to(folder):
        raise ValueError("输出须为工程目录以外的新 ZIP")
    ident, paths = render.theme_files(folder)
    for p in paths:
        if p.suffix.lower() == ".json":
            render.read(p)
    # Ship exactly the files accepted by the renderer, without editor metadata.
    target.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(target, "x") as archive:
        for p in paths:
            name = ident + "/" + p.relative_to(folder).as_posix()
            entry = zipfile.ZipInfo(name, date_time=(2000, 1, 1, 0, 0, 0))
            entry.create_system = 0
            archive.writestr(entry, p.read_bytes(), compress_type=zipfile.ZIP_DEFLATED)
    print(ident, len(paths), "SHA256", render.sha(target), target)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="cmd", required=True)
    sub.add_parser("create", help="新建含字体与许可的汀月行舟工程").add_argument("folder", type=Path)
    archive = sub.add_parser("pack", help="将已预览的主题工程打包")
    archive.add_argument("folder", type=Path)
    archive.add_argument("zip", type=Path)
    args = parser.parse_args()
    try:
        folder = args.folder.resolve()
        if args.cmd == "create":
            create(folder)
        else:
            pack(folder, args.zip.resolve())
    except (ValueError, OSError, zipfile.LargeZipFile) as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    main()
