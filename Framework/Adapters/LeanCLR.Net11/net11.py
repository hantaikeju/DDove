"""Build a pinned Windows x64 LeanCLR fork without writing to the upstream checkout."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tarfile
import tempfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
sys.path.insert(0, str(ROOT / "Tools"))
import dotnet11
import leanclr
import sdk_env

REV = "7d98994f7954ed637d7a47e9c851170239643353"
SHA = "7a814fec49febc8ab284bfebc59c4cc4bd0cdda9786099012937b86944a99d44"
OUT = ROOT / "Output/L11"
TFM = "net11.0"
PROFILE = "coreclr-net11"


def select_sdk():
    env = dotnet11.install()
    env.update(DDoveLeanCLR="1", DDoveLeanTarget=TFM)
    sdk_env.activate(env)
    bcl = dotnet11.HOME / "shared/Microsoft.NETCore.App" / dotnet11.RUNTIME
    if hashlib.sha256((bcl / "System.Private.CoreLib.dll").read_bytes()).hexdigest() != SHA:
        raise SystemExit("Expected the pinned .NET 11.0.1 Windows x64 CoreLib")
    print(f"DDove LeanCLR: SDK {dotnet11.VERSION}, CoreLib {dotnet11.RUNTIME}, {PROFILE}", flush=True)
    return bcl


def digest_tree(root):
    digest = hashlib.sha256()
    for file in sorted(root.rglob("*")):
        if file.is_file():
            digest.update(file.relative_to(root).as_posix().encode() + b"\0")
            digest.update(hashlib.sha256(file.read_bytes()).digest())
    return digest.hexdigest()


def prepare():
    repo = leanclr.SRC
    if (subprocess.check_output(["git", "-C", repo, "rev-parse", "HEAD"], text=True).strip() != REV
            or subprocess.check_output(["git", "-C", repo, "status", "--porcelain"])):
        raise SystemExit("Unexpected LeanCLR checkout. Review the .NET 11 adapter before upgrading.")
    patch = (HERE / "runtime.patch").read_text(encoding="utf-8").encode()
    mapping = (HERE / "pinvokes.json").read_text(encoding="utf-8")
    recipe = Path(__file__).read_text(encoding="utf-8").encode()
    key = hashlib.sha256(REV.encode() + patch + mapping.encode() + recipe).hexdigest()[:12]
    folder = OUT / key
    src = folder / "source"
    marker = folder / "source.sha256"
    if folder.exists():
        if not marker.is_file() or marker.read_text() != digest_tree(src):
            raise SystemExit(f"Modified LeanCLR build input. Move {folder} aside and rebuild.")
        return src
    OUT.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=OUT) as tmp:
        stage = Path(tmp) / "source"
        with tempfile.TemporaryFile() as archive:
            subprocess.run(["git", "-C", repo, "-c", "core.autocrlf=false", "archive", REV,
                            "src", "Directory.Build.props", "Directory.Build.targets", "LICENSE"],
                           stdout=archive, check=True)
            archive.seek(0)
            with tarfile.open(fileobj=archive, mode="r|") as files:
                files.extractall(stage, filter="data")
        subprocess.run(["git", "-c", "core.autocrlf=false", "apply",
                        "--directory=" + stage.relative_to(ROOT).as_posix(), "-"],
                       input=patch, cwd=ROOT, check=True)
        qcall = stage / "src/runtime/bcl/coreclr-net10/pinvokes/coreclr_qcall.cpp"
        text = qcall.read_text(encoding="utf-8")
        # Only generated suffixes whose DLL, entry point and signature match 10.0.8.
        for old, new in json.loads(mapping).items():
            if old not in text or new in text or old.split("|")[0] != new.split("|")[0]:
                raise ValueError(f"Review P/Invoke mapping for {old}")
            text = text.replace(old, new)
        qcall.write_text(text, encoding="utf-8", newline="\n")
        profiles = stage / "src/leanaot/LeanAOT/runtime-apis"
        (profiles / "coreclr-net10").rename(profiles / PROFILE)
        catalog = profiles / PROFILE / "runtime-implemented.json"
        names = catalog.read_text(encoding="utf-8")
        for old, new in json.loads(mapping).items():
            names = names.replace(old, new)
        entries = [name for name in json.loads(names) if not name.startswith((
            "System.Delegate::<BindToMethodInfo>", "System.Delegate::BindToMethodInfo",
            "System.Delegate::FindMethodHandle"))]
        entries.extend([
            "System.IRuntimeMethodInfo::GetValue(System.IRuntimeMethodInfo)",
            "System.Delegate::BindToMethodInfo(System.Object,System.IRuntimeMethodInfo,System.RuntimeType,System.DelegateBindingFlags)",
            "System.Delegate::GetMethodDesc(System.Runtime.CompilerServices.ObjectHandleOnStack)",
            "System.Delegate::CreateMethodInfo(System.Runtime.CompilerServices.MethodDesc*,System.Runtime.CompilerServices.ObjectHandleOnStack)",
        ])
        catalog.write_text(json.dumps(sorted(set(entries)), indent=2) + "\n", encoding="utf-8", newline="\n")
        folder.mkdir()
        stage.rename(src)
        marker.write_text(digest_tree(src))
    return src


def check():
    bcl = select_sdk()
    src = prepare()
    cmake = leanclr.cmake_path()
    build = src.parent / "run"
    subprocess.run([cmake, "-S", src / "src/tools/leanrun", "-B", build, "-A", "x64",
                    "-DLEANCLR_BCL_ADAPTER=CORECLR_NET11"], cwd=ROOT, check=True)
    subprocess.run([cmake, "--build", build, "--config", "Release", "--target", "leanrun",
                    "--parallel", "8"], cwd=ROOT, check=True)
    tests = [(src / "src/tests/managed-net10" / leanclr.SMOKE,
              src.parent / "dotnet" / leanclr.SMOKE / "Release" / TFM),
             (ROOT / "Framework/Tests/Smoke/LeanNet11", src.parent / "artifacts/bin/LeanNet11/release")]
    for project, output in tests:
        args = [] if project.name == leanclr.SMOKE else ["--artifacts-path", src.parent / "artifacts"]
        subprocess.run([dotnet11.EXE, "build", project, "-c", "Release", "--nologo", *args],
                       cwd=ROOT, env=dict(os.environ, LEANCLR_OUT_ROOT=str(src.parent)), check=True)
        result = subprocess.run([build / "bin/Release/leanrun.exe", "-l", output, "-l", bcl, project.name],
                                cwd=build, capture_output=True, timeout=60, encoding="utf-8", errors="replace")
        print(project.name, result.stdout, result.stderr, flush=True)
        if result.returncode or "ok!" not in result.stdout.splitlines() or "[ERROR]" in result.stdout + result.stderr:
            raise SystemExit(f"LeanCLR failed {project.name} ({result.returncode})")
    print("DDOVE_LEAN_NET11_OK")


if __name__ == "__main__":
    check()
