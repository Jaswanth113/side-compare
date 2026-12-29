#!/usr/bin/env python3
"""Builds the Mac and Linux downloads into dist/.

Usage: python desktop/package.py [--dotnet PATH] [--rcodesign PATH] [--published FOLDER] [target ...]

Targets: osx-arm64 osx-x64 linux-x64 linux-arm64 (all of them by default). Any of them can be built on any system.
Needs the .NET 10 SDK. A Mac app must carry a signature, even one without an identity, or macOS calls it damaged.
On a Mac that is done with codesign. Elsewhere, give the path to rcodesign (https://github.com/indygreg/apple-platform-rs).
"""
import argparse, gzip, io, plistlib, re, shutil, subprocess, sys, tarfile, time, zipfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
WORK = ROOT / "bin" / "package"
DIST = ROOT / "dist"
PROJECT = HERE / "Side-Compare.csproj"
VERSION = re.search(r"<Version>(.+?)</Version>", PROJECT.read_text("utf-8")).group(1)
TARGETS = {"osx-arm64": "mac-apple-silicon", "osx-x64": "mac-intel", "linux-x64": "linux-x64", "linux-arm64": "linux-arm64"}
NOW = int(time.time())
SUMMARY = "Compare and merge files and folders"

DESKTOP = f"""[Desktop Entry]
Type=Application
Name=Side-Compare
GenericName=File and folder comparison
Comment={SUMMARY}
Exec=side-compare %F
Icon=side-compare
Terminal=false
Categories=Development;
Keywords=diff;merge;compare;files;folders;sync;
StartupWMClass=side-compare
"""

CONTROL = """Package: side-compare
Version: {version}
Section: devel
Priority: optional
Architecture: {arch}
Installed-Size: {size}
Depends: libc6 (>= 2.27), libgcc-s1, libstdc++6, libfontconfig1, libx11-6, libice6, libsm6, libssl3t64 | libssl3 | libssl1.1
Recommends: xdg-utils, libglib2.0-bin
Maintainer: Jaswanth113 <143773331+Jaswanth113@users.noreply.github.com>
Homepage: https://github.com/Jaswanth113/side-compare
Description: """ + SUMMARY + """
 Side-Compare shows two files or folders side by side, marks what changed, and
 copies changes across with one click. It compares text, folders, tables,
 pictures, binary files and media tags, merges text and folders with a common
 base, and syncs folders after a preview.
"""


def publish(dotnet, target):
    out = WORK / target
    shutil.rmtree(out, ignore_errors=True)
    subprocess.run([dotnet, "publish", str(PROJECT), "--no-restore", "-c", "Release", "-r", target, "-v", "q", "--nologo", "-o", str(out)], check=True)
    for f in out.iterdir():
        # Nobody needs to know where this was built.
        if str(ROOT).encode() in f.read_bytes() or str(ROOT).encode("utf-16le") in f.read_bytes():
            sys.exit(f"{f.name} contains the path of the build folder.")
    return out


def mac(files, target, rcodesign):
    app = WORK / f"app-{target}" / "Side-Compare.app"
    shutil.rmtree(app.parent, ignore_errors=True)
    for folder in ("MacOS", "Resources"):
        (app / "Contents" / folder).mkdir(parents=True)
    for f in files.iterdir():
        shutil.copyfile(f, app / "Contents" / "MacOS" / f.name)
    shutil.copyfile(HERE / "icon.icns", app / "Contents" / "Resources" / "Side-Compare.icns")
    for f in (ROOT / "LICENSE", HERE / "THIRD-PARTY-NOTICES.txt"):
        shutil.copyfile(f, app / "Contents" / "Resources" / (f.stem + ".txt"))
    (app / "Contents" / "Info.plist").write_bytes(plistlib.dumps({
        "CFBundleName": "Side-Compare", "CFBundleDisplayName": "Side-Compare", "CFBundleExecutable": "side-compare",
        "CFBundleIdentifier": "io.github.jaswanth113.side-compare", "CFBundleIconFile": "Side-Compare", "CFBundlePackageType": "APPL",
        "CFBundleInfoDictionaryVersion": "6.0", "CFBundleShortVersionString": VERSION, "CFBundleVersion": VERSION, "CFBundleDevelopmentRegion": "en",
        "LSMinimumSystemVersion": "14.0", "LSApplicationCategoryType": "public.app-category.developer-tools",
        "NSHighResolutionCapable": True, "NSPrincipalClass": "NSApplication", "NSHumanReadableCopyright": "MIT licence"}))
    (app / "Contents" / "MacOS" / "side-compare").chmod(0o755)
    if rcodesign:
        subprocess.run([rcodesign, "sign", str(app)], check=True, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
    elif sys.platform == "darwin":
        subprocess.run(["codesign", "--force", "--deep", "--sign", "-", str(app)], check=True)
    else:
        sys.exit("A Mac app must be signed. Give the path to rcodesign with --rcodesign.")
    out = DIST / f"Side-Compare-{TARGETS[target]}.zip"
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for f in sorted(app.rglob("*")):
            if f.is_file():
                # The mode is written by hand, because Windows does not keep the one that lets macOS run the program.
                info = zipfile.ZipInfo(f.relative_to(app.parent).as_posix(), time.gmtime(NOW)[:6])
                info.create_system, info.compress_type = 3, zipfile.ZIP_DEFLATED
                info.external_attr = (0o100755 if f.parent.name == "MacOS" else 0o100644) << 16
                z.writestr(info, f.read_bytes())
    return [out]


def tar(entries, mode):
    """Packs {path: (data, mode)}, where text data with mode None is a link."""
    raw, made = io.BytesIO(), set()
    with tarfile.open(fileobj=raw, mode=mode, format=tarfile.GNU_FORMAT) as t:
        def add(name, kind, perm, data=b"", link=""):
            i = tarfile.TarInfo(name)
            i.type, i.mode, i.size, i.linkname, i.mtime, i.uname, i.gname = kind, perm, len(data), link, NOW, "root", "root"
            t.addfile(i, io.BytesIO(data))
        for name, (data, perm) in entries.items():
            parts = name.split("/")
            for n in range(1, len(parts)):
                folder = "/".join(parts[:n])
                if folder not in made and folder != ".":
                    made.add(folder)
                    add(folder, tarfile.DIRTYPE, 0o755)
            if perm is None:
                add(name, tarfile.SYMTYPE, 0o777, link=data)
            else:
                add(name, tarfile.REGTYPE, perm, data)
    return raw.getvalue()


def linux(files, target):
    program = {f.name: (f.read_bytes(), 0o755 if f.name == "side-compare" else 0o644) for f in sorted(files.iterdir())}
    licence, notices = (ROOT / "LICENSE").read_bytes(), (HERE / "THIRD-PARTY-NOTICES.txt").read_bytes()
    icon = (HERE / "icon.png").read_bytes()

    folder = f"side-compare-{VERSION}"
    entries = {f"{folder}/{n}": v for n, v in program.items()}
    entries.update({f"{folder}/LICENSE": (licence, 0o644), f"{folder}/THIRD-PARTY-NOTICES.txt": (notices, 0o644), f"{folder}/side-compare.png": (icon, 0o644), f"{folder}/side-compare.desktop": (DESKTOP.encode(), 0o644)})
    archive = DIST / f"side-compare-{TARGETS[target]}.tar.gz"
    archive.write_bytes(gzip.compress(tar(entries, "w"), 9, mtime=NOW))

    lib, share = "./usr/lib/side-compare", "./usr/share"
    entries = {f"{lib}/{n}": v for n, v in program.items()}
    entries.update({"./usr/bin/side-compare": ("../lib/side-compare/side-compare", None), f"{share}/applications/side-compare.desktop": (DESKTOP.encode(), 0o644),
                    f"{share}/icons/hicolor/512x512/apps/side-compare.png": (icon, 0o644), f"{share}/doc/side-compare/copyright": (licence + b"\n" + notices, 0o644)})
    size = sum(len(d) for d, p in entries.values() if p is not None) // 1024
    arch = {"linux-x64": "amd64", "linux-arm64": "arm64"}[target]
    members = {"debian-binary": b"2.0\n", "control.tar.gz": tar({"./control": (CONTROL.format(version=VERSION, arch=arch, size=size).encode(), 0o644)}, "w:gz"), "data.tar.xz": tar(entries, "w:xz")}
    deb = DIST / f"side-compare-linux-{arch}.deb"
    with open(deb, "wb") as f:
        f.write(b"!<arch>\n")
        for name, data in members.items():
            f.write(f"{name:<16}{NOW:<12}{0:<6}{0:<6}{'100644':<8}{len(data):<10}`\n".encode() + data + b"\n" * (len(data) % 2))
    return [archive, deb]


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--dotnet", default="dotnet")
    p.add_argument("--rcodesign")
    p.add_argument("--published", type=Path, help="folder with one published build per target, instead of building them")
    p.add_argument("target", nargs="*", choices=[[], *TARGETS])
    a = p.parse_args()
    DIST.mkdir(exist_ok=True)
    targets = a.target or list(TARGETS)
    if not a.published:
        subprocess.run([a.dotnet, "restore", str(PROJECT), "-v", "q"], check=True)

    def make(target):
        files = a.published / target if a.published else publish(a.dotnet, target)
        return mac(files, target, a.rcodesign) if target.startswith("osx") else linux(files, target)

    with ThreadPoolExecutor(2) as pool:
        for made in pool.map(make, targets):
            for f in made:
                print(f"{f.name}  {f.stat().st_size / 1e6:.1f} MB")


if __name__ == "__main__":
    main()
