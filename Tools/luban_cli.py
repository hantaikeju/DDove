"""Install the verified Luban CLI in DDove's local tool directory."""
import hashlib
from pathlib import Path
import shutil
import subprocess
import tempfile
import urllib.request

import workspace_env

ROOT = Path(__file__).resolve().parents[1]
PIN = workspace_env.toolchain()["luban"]
VERSION = PIN["version"]
DIGEST = PIN["sha256"]
URL = f"https://github.com/focus-creative-games/luban/releases/download/v{VERSION}/Luban.7z"


def install(extractor=None):
    local = ROOT / ".local"
    folder = local / "tools" / f"luban-{VERSION}"
    dll = folder / "Luban/Luban.dll"
    if not dll.exists():
        archive = local / "downloads" / f"Luban-{VERSION}.7z"
        archive.parent.mkdir(parents=True, exist_ok=True)
        folder.parent.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=local) as tmp:
            source = archive if archive.exists() else Path(tmp) / "Luban.7z"
            if not source.exists():
                with urllib.request.urlopen(URL, timeout=90) as response, source.open("wb") as output:
                    shutil.copyfileobj(response, output)
            if hashlib.sha256(source.read_bytes()).hexdigest() != DIGEST:
                raise SystemExit(f"Wrong checksum: {source}")
            if source != archive:
                source.replace(archive)
            staged = Path(tmp) / "cli"
            if extractor:
                subprocess.run([extractor, "x", "-y", "-sccUTF-8", "-o" + str(staged), archive], check=True)
            else:
                try:
                    import py7zr
                except ImportError:
                    raise SystemExit("Run Launchers/Setup.exe to install Luban.")
                with py7zr.SevenZipFile(archive) as package:
                    package.extractall(staged)
            if not (staged / "Luban/Luban.dll").is_file():
                raise SystemExit("Unexpected Luban archive layout")
            staged.rename(folder)
    cmd = ["dotnet", "--roll-forward", "LatestMajor", str(dll)]
    # This release prints --version to stderr and returns 1.
    probe = subprocess.run([*cmd, "--version"], text=True, encoding="utf-8",
                           stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    version = probe.stdout.strip()
    if probe.returncode not in (0, 1) or not version.startswith(f"Luban {VERSION}+"):
        raise SystemExit(f"Unexpected Luban version: {version}")
    return cmd


if __name__ == "__main__":
    print(f"Luban {VERSION}: {install()[-1]}")
