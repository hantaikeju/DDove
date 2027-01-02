"""Build LeanCLR and execute its upstream .NET 10 smoke test on Windows x64."""
import hashlib
import os
from pathlib import Path
import re
import shutil
import subprocess

import sdk_env
import workspace_env

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "Engine/LeanCLR"
OUT = ROOT / "Output/LeanCLR"
PIN = workspace_env.toolchain()["net10"]
BCL = PIN["runtime"]
CORELIB_SHA = PIN["coreLibSha256"]
SMOKE = "ManagedNet10.Smoke"


def cmake_path():
    cmake = shutil.which("cmake")
    if cmake:
        return cmake
    vswhere = Path(os.environ["ProgramFiles(x86)"]) / "Microsoft Visual Studio/Installer/vswhere.exe"
    paths = subprocess.check_output([
        vswhere, "-latest", "-products", "*", "-requires",
        "Microsoft.VisualStudio.Component.VC.Tools.x86.x64", "-find",
        r"Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe",
        "-utf8"], text=True, encoding="utf-8").splitlines()
    if not paths:
        raise SystemExit("Install the Visual Studio C++ and CMake components")
    return paths[0]


def sdk10_root():
    local = ROOT / ".local/tools" / ("dotnet-" + PIN["sdk"])
    if os.environ.get("DDOVE_LEAN_DOTNET"):
        return Path(os.environ["DDOVE_LEAN_DOTNET"])
    return local if (local / "dotnet.exe").is_file() else Path(os.environ["ProgramFiles"]) / "dotnet"


def sdk10_environment():
    """Resolve SDK 10 independently of the launching editor or terminal."""
    root = sdk10_root()
    if not (root / "dotnet.exe").is_file():
        raise SystemExit("Set DDOVE_LEAN_DOTNET to the .NET 10 installation directory")
    env = sdk_env.isolated(root)
    sdk = subprocess.check_output([root / "dotnet.exe", "--version"], cwd=ROOT, env=env, text=True).strip()
    if not sdk.startswith("10."):
        raise SystemExit(f"LeanCLR requires SDK 10, found {sdk}. Set DDOVE_LEAN_DOTNET to an isolated SDK 10.")
    return env, sdk


def select_compatibility_sdk():
    """Isolate the published player's compiler, hostfxr and runtime from the editor."""
    env, sdk = sdk10_environment()
    sdk_env.activate(env)
    os.environ["DDoveLeanCLR"] = "1"
    print(f"DDove LeanCLR compatibility: SDK {sdk}, CoreLib {BCL}", flush=True)


def runtime_dir():
    runtimes = subprocess.check_output(["dotnet", "--list-runtimes"], text=True)
    for line in runtimes.splitlines():
        match = re.fullmatch(r"Microsoft\.NETCore\.App (\S+) \[(.+)\]", line)
        if match and match[1] == BCL:
            path = Path(match[2]) / BCL
            if hashlib.sha256((path / "System.Private.CoreLib.dll").read_bytes()).hexdigest() == CORELIB_SHA:
                return path
    raise SystemExit(f"Expected Microsoft.NETCore.App {BCL} win-x64 with matching CoreLib")


def main():
    if os.name != "nt":
        raise SystemExit("This build procedure targets Windows x64")
    if not (SRC / "src/tools/leanrun/CMakeLists.txt").is_file():
        raise SystemExit("Run git submodule update --init --depth 1 Engine/LeanCLR")
    select_compatibility_sdk()
    runtime = runtime_dir()
    cmake = cmake_path()
    subprocess.run([cmake, "-S", SRC / "src/tools/leanrun", "-B", OUT, "-A", "x64",
                    "-DLEANCLR_BCL_ADAPTER=CORECLR_NET10"], cwd=ROOT, check=True)
    subprocess.run([cmake, "--build", OUT, "--config", "Release", "--target", "leanrun",
                    "--parallel", "4"], cwd=ROOT, check=True)
    project = SRC / "src/tests/managed-net10" / SMOKE / (SMOKE + ".csproj")
    subprocess.run(["dotnet", "build", project, "-c", "Release", "--nologo"], cwd=ROOT,
                   env=dict(os.environ, LEANCLR_OUT_ROOT=str(OUT)), check=True)
    result = subprocess.check_output([OUT / "bin/Release/leanrun.exe", "-l",
                                      OUT / "dotnet" / SMOKE / "Release/net10.0",
                                      "-l", runtime, SMOKE], cwd=OUT, timeout=60, text=True)
    print(result)
    if "ok!" not in result.splitlines():
        raise SystemExit("LeanCLR smoke test did not report success")


if __name__ == "__main__":
    main()
