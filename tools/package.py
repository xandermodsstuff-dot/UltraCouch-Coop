"""Builds the release download: a zip in the Thunderstore / r2modman layout, plus the bare DLL.

    python tools/package.py              build (Release) and package
    python tools/package.py --no-build   package the DLL already in bin/Release

Writes dist/UltraCouch_Coop-<version>.zip (manifest.json, icon.png, README.md, CHANGELOG.md, LICENSE and
UltrakillSplitscreen.dll at the top level, as r2modman expects) and dist/UltrakillSplitscreen.dll. The version must
match in UltrakillSplitscreen.csproj, src/Plugin.cs and package/manifest.json.
"""
import argparse
import hashlib
import json
import re
import shutil
import subprocess
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
REPO = "https://github.com/xandermodsstuff-dot/UltraCouch-Coop"
RAW = "https://raw.githubusercontent.com/xandermodsstuff-dot/UltraCouch-Coop/main/"
DLL = "UltrakillSplitscreen.dll"


def versions() -> dict:
    csproj = (ROOT / "UltrakillSplitscreen.csproj").read_text(encoding="utf-8")
    plugin = (ROOT / "src" / "Plugin.cs").read_text(encoding="utf-8")
    manifest = json.loads((ROOT / "package" / "manifest.json").read_text(encoding="utf-8"))
    return {
        "UltrakillSplitscreen.csproj": re.search(r"<Version>([^<]+)</Version>", csproj).group(1),
        "src/Plugin.cs": re.search(r'Version = "([^"]+)"', plugin).group(1),
        "package/manifest.json": manifest["version_number"],
    }


def package_readme() -> str:
    # The package README is read outside GitHub (r2modman, Thunderstore), so links into the repo must be absolute.
    text = (ROOT / "README.md").read_text(encoding="utf-8")
    text = text.replace('src="docs/', f'src="{RAW}docs/')
    text = text.replace("](docs/", f"]({RAW}docs/")
    text = text.replace("](LICENSE)", f"]({REPO}/blob/main/LICENSE)")
    return text


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--no-build", action="store_true")
    args = parser.parse_args()

    found = versions()
    if len(set(found.values())) != 1:
        print("Version mismatch: " + ", ".join(f"{k} {v}" for k, v in found.items()))
        return 1
    version = next(iter(found.values()))

    if not args.no_build:
        subprocess.run(["dotnet", "build", str(ROOT / "UltrakillSplitscreen.csproj"), "-c", "Release", "-nologo",
                        "-v", "q", "-p:NoInstall=true"], check=True)
    dll = ROOT / "bin" / "Release" / DLL
    if not dll.exists():
        print(f"No {dll}: build first")
        return 1

    dist = ROOT / "dist"
    dist.mkdir(exist_ok=True)
    zip_path = dist / f"UltraCouch_Coop-{version}.zip"
    files = {
        "manifest.json": (ROOT / "package" / "manifest.json").read_bytes(),
        "icon.png": (ROOT / "package" / "icon.png").read_bytes(),
        "README.md": package_readme().encode("utf-8"),
        "CHANGELOG.md": (ROOT / "CHANGELOG.md").read_bytes(),
        "LICENSE": (ROOT / "LICENSE").read_bytes(),
        DLL: dll.read_bytes(),
    }
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        for name, data in files.items():
            z.writestr(name, data)
    shutil.copyfile(dll, dist / DLL)

    for path in (zip_path, dist / DLL):
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        print(f"{path.relative_to(ROOT)}  {path.stat().st_size:,} bytes  sha256 {digest}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
