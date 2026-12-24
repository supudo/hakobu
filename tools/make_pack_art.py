"""Pack art for the app and the stores (documentation/prompt-dev-pack-art.md).

Reads the delivered art in design/packs/assets/packs/ (see its README.md) and writes the app's files. It never draws
or changes the art. Run it again after each design round, then build:

    python tools/make_pack_art.py          (from github/; needs the resvg_py and Pillow packages)

The app draws the SVGs at run time through Svg.Skia (Controls/PackArt, Rendering/PackPictures): measured against
resvg, Svg.Skia draws these files the same (differences only in anti-aliased edge pixels), and the SVGs are a few KB
each, where PNGs at the app's sizes would be ten to fifty times larger.

App (Hakobu/Resources/Raw/Art/), every file that exists for a pack in the catalog or the bundle ("all"):
- packs/pack_<id>_banner[_kami][_dark].svg and packs/pack_<id>_thumb[_kami][_dark].svg
- badges/badge_<id>_<type>.svg, the transparent badge (never the opaque _1024.png)
- pack_art.txt: the list of those files. The app reads it to know which packs have art: a pack without its file
  keeps the drawn look (the mini board, the drawn badge). Files no longer in the design are removed.

Stores (design/packs/export/, outside github/: nothing for the stores goes into the app):
- badge_<id>_<type>_gamecenter_1024.png (Game Center) and badge_<id>_<type>_playgames_512.png (Play Games), opaque,
  from the square badge_<id>_<type>_1024.png.
- pack_<id>_store_1024.png (App Store) and pack_<id>_addon_300.png (Microsoft Store), copied when they exist.

The 15 general achievements (design/achievements1/, see its README.md; ids from Services/AchievementBook.cs):
- app: badges/badge_<id>.svg from ach_<id>.svg, drawn in the same large places as the pack badges.
- stores: ach_<id>_gamecenter_1024.png and ach_<id>_playgames_512.png in design/packs/export/, opaque.
"""
import re
import shutil
from io import BytesIO
from pathlib import Path

import resvg_py
from PIL import Image

GITHUB = Path(__file__).resolve().parents[1]
DESIGN = GITHUB.parent / "design" / "packs"
ART = DESIGN / "assets" / "packs"
EXPORT = DESIGN / "export"
APP_ART = GITHUB / "Hakobu" / "Resources" / "Raw" / "Art"
PACKS = APP_ART / "packs"
BADGES = APP_ART / "badges"
MANIFEST = APP_ART / "pack_art.txt"
CATALOG = GITHUB / "Hakobu" / "Services" / "PackCatalog.cs"
GENERAL_ART = GITHUB.parent / "design" / "achievements1"
BOOK = GITHUB / "Hakobu" / "Services" / "AchievementBook.cs"

TYPES = ["first", "half", "done", "perfect", "summit"]
KINDS = ["banner", "thumb"]
VARIANTS = ["", "_dark", "_kami", "_kami_dark"]
SIZES = {"banner": (1600, 900), "thumb": (512, 512)}


def pack_ids() -> list[str]:
    # The catalog's packs in its order, then the bundle.
    ids = re.findall(r'new\("(\w+)", "\w+\.skbn"', CATALOG.read_text(encoding="utf-8"))
    if not ids:
        raise SystemExit(f"make_pack_art: no packs found in {CATALOG}")
    return ids + ["all"]


def general_ids() -> list[str]:
    # The general achievements in the book's order (the entries without a pack).
    text = BOOK.read_text(encoding="utf-8")
    block = text[text.index("General { get; }"):]
    ids = re.findall(r'new\("(\w+)", "ic_\w+"', block[:block.index("};")])
    if not ids:
        raise SystemExit(f"make_pack_art: no general achievements found in {BOOK}")
    return ids


def check(path: Path, width: int, height: int) -> None:
    # Every SVG must render; a broken file would leave a blank picture in the app.
    data = bytes(resvg_py.svg_to_bytes(svg_string=path.read_text(encoding="utf-8"), width=width, height=height))
    Image.open(BytesIO(data)).load()


def opaque(path: Path, px: int, target: Path) -> None:
    image = Image.open(path).convert("RGBA")
    flat = Image.new("RGB", image.size, (255, 255, 255))
    flat.paste(image, mask=image.getchannel("A"))
    if flat.size != (px, px):
        flat = flat.resize((px, px), Image.LANCZOS)
    flat.save(target, optimize=True)


def main() -> None:
    PACKS.mkdir(parents=True, exist_ok=True)
    BADGES.mkdir(parents=True, exist_ok=True)
    EXPORT.mkdir(parents=True, exist_ok=True)
    written: list[str] = []
    missing: list[str] = []
    for pack in pack_ids():
        files = []
        for kind in KINDS:
            for variant in VARIANTS:
                name = f"pack_{pack}_{kind}{variant}.svg"
                if (ART / name).exists():
                    check(ART / name, *SIZES[kind])
                    shutil.copyfile(ART / name, PACKS / name)
                    files.append(f"packs/{name}")
        for kind in TYPES:
            name = f"badge_{pack}_{kind}.svg"
            if (ART / name).exists():
                check(ART / name, 1024, 1024)
                shutil.copyfile(ART / name, BADGES / name)
                files.append(f"badges/{name}")
            square = ART / f"badge_{pack}_{kind}_1024.png"
            if square.exists():
                opaque(square, 1024, EXPORT / f"badge_{pack}_{kind}_gamecenter_1024.png")
                opaque(square, 512, EXPORT / f"badge_{pack}_{kind}_playgames_512.png")
        for store in (f"pack_{pack}_store_1024.png", f"pack_{pack}_addon_300.png"):
            if (ART / store).exists():
                shutil.copyfile(ART / store, EXPORT / store)
        if files:
            size = sum((APP_ART / f).stat().st_size for f in files)
            print(f"{pack}: {len(files)} files, {size / 1024:.1f} KB")
            written += files
        else:
            missing.append(pack)

    general = []
    for ach in general_ids():
        source = GENERAL_ART / f"ach_{ach}.svg"
        if source.exists():
            check(source, 1024, 1024)
            shutil.copyfile(source, BADGES / f"badge_{ach}.svg")
            general.append(f"badges/badge_{ach}.svg")
        else:
            missing.append(ach)
        square = GENERAL_ART / f"ach_{ach}_1024.png"
        if square.exists():
            opaque(square, 1024, EXPORT / f"ach_{ach}_gamecenter_1024.png")
            opaque(square, 512, EXPORT / f"ach_{ach}_playgames_512.png")
    if general:
        size = sum((APP_ART / f).stat().st_size for f in general)
        print(f"general achievements: {len(general)} files, {size / 1024:.1f} KB")
        written += general

    # Remove what the design no longer has, so the app never shows stale art.
    for folder, prefix in ((PACKS, "packs"), (BADGES, "badges")):
        for old in folder.iterdir():
            if f"{prefix}/{old.name}" not in written:
                old.unlink()
                print(f"removed {prefix}/{old.name}")

    MANIFEST.write_text(
        "# Generated by tools/make_pack_art.py from design/packs/assets/packs and design/achievements1; do not edit.\n"
        + "".join(f"{f}\n" for f in written), encoding="utf-8")
    total = sum((APP_ART / f).stat().st_size for f in written) + MANIFEST.stat().st_size
    print(f"app art: {len(written)} files, {total / 1024:.1f} KB; store files in {EXPORT}")
    print("no art yet: " + (", ".join(missing) if missing else "none"))


if __name__ == "__main__":
    main()
