#!/usr/bin/env python3
"""Generate the WiX v4-schema (.wxs) for the Rackster MSI from a publish payload.

Usage:
    python generate-wxs.py <payload-dir> <output.wxs> <version> <icon-path> [upgrade-code]

Targets WiX Toolset v6 (v4 authoring schema), built through
WixToolset.Sdk + WixToolset.UI.wixext via Rackster.Installer.wixproj.
Absolute payload/icon paths are baked in (the generated .wxs is a build
artifact and is gitignored), so no preprocessor variables are needed.
One component per payload file; .pdb files are never packaged.
"""
import hashlib
import os
import sys
import uuid
from pathlib import Path


def wix_id(text: str, prefix: str) -> str:
    """Stable, legal WiX identifier from an arbitrary string."""
    digest = hashlib.sha1(text.encode("utf-8")).hexdigest()[:16]
    return prefix + digest


def esc(path: str) -> str:
    return path.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")


def write_license_rtf(source: Path, target: Path) -> None:
    """Render the repository license as ASCII RTF without changing the text."""
    text = source.read_text(encoding="utf-8-sig")
    parts = [r"{\rtf1\ansi\uc1\deff0{\fonttbl{\f0 Segoe UI;}}\f0\fs20 "]
    for char in text:
        if char == "\n":
            parts.append("\\par\n")
        elif char == "\t":
            parts.append(r"\tab ")
        elif char in "\\{}":
            parts.append("\\" + char)
        elif 32 <= ord(char) < 127:
            parts.append(char)
        else:
            encoded = char.encode("utf-16-le")
            for i in range(0, len(encoded), 2):
                unit = int.from_bytes(encoded[i:i + 2], "little", signed=True)
                parts.append(f"\\u{unit}?")
    parts.append("}")
    target.write_text("".join(parts), encoding="ascii")


def main() -> int:
    if len(sys.argv) < 5:
        print(__doc__)
        return 2
    payload = os.path.abspath(sys.argv[1])
    out = sys.argv[2]
    version = sys.argv[3]
    icon = os.path.abspath(sys.argv[4])
    upgrade = sys.argv[5] if len(sys.argv) > 5 else str(uuid.uuid4()).upper()
    if not os.path.isdir(payload):
        print(f"payload dir not found: {payload}")
        return 1
    if not os.path.isfile(icon):
        print(f"icon not found: {icon}")
        return 1

    native_dram = Path(payload) / "rackster_dram.dll"
    if not native_dram.is_file() or native_dram.stat().st_size == 0:
        print("required native DRAM counter missing or empty: rackster_dram.dll")
        return 1

    # Keep generated license formatting alongside the publish payload.
    # The repository LICENSE is the only source for the license terms.
    license_rtf = Path(payload).parent / "Rackster.License.rtf"
    write_license_rtf(Path(__file__).resolve().parents[1] / "LICENSE", license_rtf)

    # MSI versions are x.y.z.w; keep it simple and valid.
    parts = version.split(".")
    while len(parts) < 4:
        parts.append("0")
    wix_version = ".".join(parts[:4])

    files = []
    for root, dirs, names in os.walk(payload):
        dirs.sort()
        for name in sorted(names):
            if name.lower().endswith(".pdb"):
                continue
            full = os.path.join(root, name)
            rel = os.path.relpath(full, payload).replace(os.sep, "\\")
            files.append(rel)
    if not files:
        print("payload is empty - publish first")
        return 1

    # Every intermediate directory under AppDir.
    subdirs = set()
    for rel in files:
        segments = rel.split("\\")[:-1]
        for i in range(1, len(segments) + 1):
            subdirs.add(tuple(segments[:i]))
    subdir_order = sorted(subdirs, key=lambda s: (len(s), s))

    lines = []
    a = lines.append
    a('<?xml version="1.0" encoding="utf-8"?>')
    a('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs" xmlns:ui="http://wixtoolset.org/schemas/v4/wxs/ui">')
    a('  <Package Name="Rackster" Manufacturer="Rabster Lab" Version="%s"' % wix_version)
    a('          UpgradeCode="%s" Compressed="yes">' % upgrade)
    a('    <MajorUpgrade DowngradeErrorMessage="A newer version of Rackster is already installed." />')
    # NOTE: ALLUSERS is owned by the WiX standard library - do not redefine it.
    a('    <Media Id="1" Cabinet="app.cab" EmbedCab="yes" />')
    a('    <ui:WixUI Id="WixUI_InstallDir" InstallDirectory="AppDir" />')
    a('    <WixVariable Id="WixUILicenseRtf" Value="%s" />' % esc(str(license_rtf)))
    a('    <Icon Id="AppIcon" SourceFile="%s" />' % esc(icon))
    a('    <Property Id="ARPPRODUCTICON" Value="AppIcon" />')
    a('    <Feature Id="Main" Title="Rackster" Level="1">')
    a('      <ComponentGroupRef Id="AppFiles" />')
    a('      <ComponentRef Id="StartMenuShortcut" />')
    a('    </Feature>')
    a('  </Package>')

    # --- directory tree: AppDir under ProgramFiles64Folder (v4 StandardDirectory) ---
    a('  <Fragment>')
    a('    <StandardDirectory Id="ProgramFiles64Folder">')
    a('      <Directory Id="AppDir" Name="Rackster">')
    for segs in subdir_order:
        a('        <Directory Id="%s" Name="%s">' % (wix_id("dir" + "\\".join(segs), "dir_"), segs[-1]))
    for _ in reversed(subdir_order):
        a('        </Directory>')
    a('      </Directory>')
    a('    </StandardDirectory>')
    a('  </Fragment>')

    # --- one component per payload file ---
    a('  <Fragment>')
    a('    <ComponentGroup Id="AppFiles">')
    for rel in files:
        segments = rel.split("\\")
        dir_id = "AppDir"
        for i in range(1, len(segments)):
            dir_id = wix_id("dir" + "\\".join(segments[:i]), "dir_")
        a('      <Component Id="%s" Directory="%s">' % (wix_id("file" + rel, "cmp_"), dir_id))
        a('        <File Id="%s" Source="%s\\%s" KeyPath="yes" />' % (wix_id("fil" + rel, "fil_"), esc(payload), rel))
        a('      </Component>')
    a('    </ComponentGroup>')
    a('  </Fragment>')

    # --- Start Menu shortcut (HKCU-scoped; per-user removal on uninstall) ---
    a('  <Fragment>')
    a('    <StandardDirectory Id="ProgramMenuFolder">')
    a('      <Component Id="StartMenuShortcut">')
    a('        <Shortcut Id="RacksterStartMenu" Name="Rackster" Description="Advanced Windows Task Manager"')
    a('                  Target="[AppDir]Rackster.exe" WorkingDirectory="AppDir" Icon="AppIcon" />')
    a('        <RemoveFolder Id="RemoveRacksterMenu" On="uninstall" />')
    a('        <RegistryValue Root="HKCU" Key="Software\\Rabster Lab\\Rackster" Name="shortcut"')
    a('                       Type="integer" Value="1" KeyPath="yes" />')
    a('      </Component>')
    a('    </StandardDirectory>')
    a('  </Fragment>')
    a('</Wix>')

    with open(out, "w", encoding="utf-8") as fh:
        fh.write("\n".join(lines) + "\n")
    print(f"wrote {out}: {len(files)} files, version {wix_version}, UpgradeCode {upgrade}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
