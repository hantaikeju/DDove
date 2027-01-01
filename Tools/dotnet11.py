"""Install or use the pinned, workspace-local Windows SDK without changing system PATH."""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import urllib.request
import zipfile

ROOT = Path(__file__).resolve().parents[1]
VERSION = "11.0.101"
RUNTIME = "11.0.1"
SHA512 = ("990af75124d50732a6a9455cef83ed6bdccb47e46a0aec558cddebcc7767efb7"
          "e2d84e1464dbf14f9343d00fbbee24ab43d3a82be0752e0736103a6be73d788f")
HOME = ROOT / ".local/tools" / ("dotnet-" + VERSION)
EXE = HOME / "dotnet.exe"


def verify_layout(root):
    required = ("dotnet.exe", f"sdk/{VERSION}/dotnet.dll", f"host/fxr/{RUNTIME}/hostfxr.dll",
                f"shared/Microsoft.NETCore.App/{RUNTIME}/System.Private.CoreLib.dll",
                f"shared/Microsoft.WindowsDesktop.App/{RUNTIME}/System.Windows.Forms.dll")
    for file in required:
        if not (root / file).is_file():
            raise SystemExit(f"Incomplete SDK: missing {root / file}. Move {root} aside and retry.")


def install():
    if not HOME.exists():
        name = f"dotnet-sdk-{VERSION}-win-x64.zip"
        archive = ROOT / ".local/downloads" / name
        archive.parent.mkdir(parents=True, exist_ok=True)
        HOME.parent.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=HOME.parent) as tmp:
            path = archive if archive.exists() else Path(tmp) / name
            if not path.exists():
                for host in ("builds.dotnet.microsoft.com", "dotnetcli.blob.core.windows.net"):
                    url = f"https://{host}/dotnet/Sdk/{VERSION}/{name}"
                    print(f"Fetching {url}", flush=True)
                    try:
                        with urllib.request.urlopen(url, timeout=90) as resp, path.open("wb") as out:
                            shutil.copyfileobj(resp, out, 1024 * 1024)
                        break
                    except OSError:
                        if host.startswith("dotnetcli"):
                            raise
            with path.open("rb") as f:
                h = hashlib.sha512()
                for part in iter(lambda: f.read(1024 * 1024), b""):
                    h.update(part)
            if h.hexdigest() != SHA512:
                raise SystemExit(f"Invalid .NET SDK archive: {path}")
            if path != archive:
                path.rename(archive)
            stage = Path(tmp) / "sdk"
            with zipfile.ZipFile(archive) as package:
                package.extractall(stage)
            verify_layout(stage)
            shutil.move(stage, HOME)
    verify_layout(HOME)
    env = dict(os.environ, DOTNET_ROOT=str(HOME), DOTNET_ROOT_X64=str(HOME),
               PATH=str(HOME) + os.pathsep + os.environ["PATH"], DOTNET_NOLOGO="1",
               DOTNET_CLI_TELEMETRY_OPTOUT="1", DDoveUseNet11="1", DOTNET_CLI_UI_LANGUAGE="en-US")
    for key in ("DDoveLeanCLR", "DOTNET_HOST_PATH", "MSBuildSDKsPath", "DOTNET_ROLL_FORWARD"):
        env.pop(key, None)
    actual = subprocess.check_output([EXE, "--version"], env=env, cwd=ROOT, text=True).strip()
    if actual != VERSION:
        raise SystemExit(f"Expected {VERSION}, found {actual}")
    return env


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--exec", action="store_true", help="Run a command in the SDK 11 environment")
    mode.add_argument("--launch", action="store_true", help="Open a graphical application and return")
    parser.add_argument("args", nargs=argparse.REMAINDER)
    options = parser.parse_args()
    cmd = options.args
    if cmd and cmd[0] == "--":
        cmd = cmd[1:]
    env = install()
    if options.exec or options.launch:
        if not cmd:
            parser.error("Missing application")
        if cmd[0] == "dotnet":
            cmd[0] = str(EXE)
        if options.launch:
            subprocess.Popen(cmd, env=env, close_fds=True)
            raise SystemExit(0)
        raise SystemExit(subprocess.call(cmd, env=env))
    raise SystemExit(subprocess.call([EXE, *(cmd or ["--info"])], env=env))
