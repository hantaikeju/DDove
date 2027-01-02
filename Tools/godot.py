"""Install the pinned Windows .NET editor locally and run the C# scene."""
import hashlib
from pathlib import Path
import os
import shutil
import subprocess
import tempfile
import urllib.request
import zipfile

import workspace_env

ROOT = Path(__file__).resolve().parents[1]
PIN = workspace_env.toolchain()["godot"]
NAME = f"Godot_v{PIN['release']}_mono_win64"
SHA256 = PIN["sha256"]
VERSION = PIN["version"]
LOCAL = ROOT / ".local"
SAMPLE = ROOT / "Framework/Tests/Smoke/Godot"


def install():
    archive = LOCAL / "downloads" / (NAME + ".zip")
    tools = LOCAL / "tools"
    tools.mkdir(parents=True, exist_ok=True)
    archive.parent.mkdir(exist_ok=True)
    if not archive.exists():
        url = f"https://godot-releases.nbg1.your-objectstorage.com/{PIN['release']}/{archive.name}"
        with tempfile.TemporaryDirectory(dir=archive.parent) as tmp:
            path = Path(tmp) / archive.name
            with urllib.request.urlopen(url, timeout=120) as response, path.open("wb") as out:
                shutil.copyfileobj(response, out)
            if hashlib.sha256(path.read_bytes()).hexdigest() != SHA256:
                raise SystemExit("Godot download checksum mismatch")
            path.replace(archive)
    elif hashlib.sha256(archive.read_bytes()).hexdigest() != SHA256:
        raise SystemExit(f"Godot checksum mismatch: {archive}")
    editor = tools / NAME / (NAME + "_console.exe")
    if not editor.exists():
        with tempfile.TemporaryDirectory(dir=tools) as tmp, zipfile.ZipFile(archive) as package:
            package.extractall(tmp)
            (Path(tmp) / NAME).rename(editor.parent)
    return editor


def main():
    if os.name != "nt":
        raise SystemExit("This editor package requires Windows x64")
    editor = install()
    version = subprocess.check_output([editor, "--headless", "--version"], text=True).strip()
    if version != VERSION:
        raise SystemExit(f"Unexpected editor: {version}")
    print(editor, flush=True)
    env = dict(os.environ, NUGET_PACKAGES=str(LOCAL / "nuget-godot"))
    subprocess.run(["dotnet", "build", "GodotSmoke.csproj", "--nologo"], cwd=SAMPLE,
                   env=env, check=True)
    result = subprocess.run([editor, "--headless", "--path", SAMPLE, "--quit-after", "8"],
                            stdout=subprocess.PIPE, text=True, timeout=60, check=True)
    print(result.stdout)
    if "DDOVE_GODOT_CSHARP_OK" not in result.stdout.splitlines():
        raise SystemExit("C# scene did not reach _Ready()")


if __name__ == "__main__":
    main()
