"""Validate DDove's Godot 4.8 and LeanCLR.Godot integration inputs."""
import json
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parents[3]
SDK = ROOT / "ThirdParty/LeanCLR.Godot"
GODOT = ROOT / "Engine/Godot"
LEAN = ROOT / "Engine/LeanCLR"
GODOT_REV = "6b1d9928daae3867beddb1110a99468b4b09cf34"
SDK_REV = "525d29f9a08a4ff10a3a90351c2aaaf81b70dfa9"


def git(path, *args):
    return subprocess.check_output(["git", "-C", path, *args], text=True).strip()


def check_sources():
    for repo in (GODOT, SDK, LEAN):
        if not (repo / ".git").exists():
            raise SystemExit(f"Initialize submodule {repo.name} first")
    spec = json.loads((SDK / "dependencies.json").read_text(encoding="utf-8"))
    for repo, revision in [(GODOT, GODOT_REV), (SDK, SDK_REV), (LEAN, spec["leanclr"]["commit"])]:
        expected = git(ROOT, "rev-parse", ":" + repo.relative_to(ROOT).as_posix())
        if (expected != revision or git(repo, "rev-parse", "HEAD") != revision
                or git(repo, "status", "--porcelain")):
            raise SystemExit(f"Unreviewed revision or modified checkout: {repo.name}")
    if spec["leanclr"]["commit"] != git(SDK, "rev-parse", "HEAD:extern/leanclr"):
        raise SystemExit("LeanCLR pin differs from the integration SDK")
    return spec


def export_patch():
    raw = (SDK / "godot_patches/m0/export-policy.patch").read_text(encoding="utf-8")
    # Only refresh unchanged context in the Android hunk.
    prefix, android = raw.split("--- a/platform/android/export/export_plugin.cpp")
    if android.count(".NET 9") != 2 or android.count("net9.0") != 1:
        raise ValueError("Upstream Android patch changed")
    adjusted = android.replace(".NET 9", ".NET 10").replace("net9.0", "net10.0")
    for old, new in zip(android.splitlines(), adjusted.splitlines()):
        if old != new and not old.startswith(" "):
            raise ValueError("Refusing to change patch operations")
    return (prefix + "--- a/platform/android/export/export_plugin.cpp" + adjusted).encode()


def managed_arity(signature):
    # Each top-level comma separates an argument from the next type (last is return).
    depth = count = 0
    for char in signature:
        if char == "<":
            depth += 1
        elif char == ">":
            depth -= 1
            if depth < 0:
                raise ValueError("Unexpected closing angle bracket")
        elif char == "," and depth == 0:
            count += 1
    if depth or not signature.strip() or re.search(r"(^|,)\s*(,|$)", signature):
        raise ValueError("Malformed delegate signature")
    return count


def callbacks(header, managed):
    types = dict(re.findall(r"using Func(\w+) = [^;]*?\(GD_CLR_STDCALL \*\)\(([^;]*)\);", header))
    fields = re.findall(r"^\s*Func(\w+)\s+(\w+);", header, re.M)
    delegates = re.findall(r"public\s+delegate\*\s+unmanaged<([^;]+)>\s+(\w+);", managed)
    names = [name for _, name in delegates]
    if not names or fields != [(name, name) for name in names] or len(set(names)) != len(names):
        raise ValueError("Unexpected callback names, order or count")
    result = {}
    for signature, name in delegates:
        args = types[name].strip()
        count = managed_arity(signature)
        if count != (args.count(",") + 1 if args else 0):
            raise ValueError(f"Native/managed argument count differs for {name}")
        result[name] = count
    return result


def verify():
    spec = check_sources()
    patch = export_patch()
    subprocess.run(["git", "apply", "--check", "-"], cwd=GODOT, input=patch, check=True)
    mono = GODOT / "modules/mono"
    header = (mono / "mono_gd/gd_mono_cache.h").read_text(encoding="utf-8")
    managed = (mono / "glue/GodotSharp/GodotSharp/Core/Bridge/ManagedCallbacks.cs").read_text(encoding="utf-8")
    table = callbacks(header, managed)
    if len(table) != 43 or table.get("ScriptManagerBridge_UpdateScriptTrampolines") != 5:
        raise ValueError("Review Godot 4.8 callback contract")
    print(f"Godot 4.8: export patch applies, {len(table)} callbacks match by name, order and arity.")
    return spec, patch, table


if __name__ == "__main__":
    verify()
