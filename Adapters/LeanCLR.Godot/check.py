"""Check the pinned 4.8 source surfaces without patching any upstream checkout."""
import json
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parents[2]
SDK = ROOT / "ThirdParty/LeanCLR.Godot"
GODOT = ROOT / "Engine/Godot"
LEAN = ROOT / "Engine/LeanCLR"


def git(path, *args):
    return subprocess.check_output(["git", "-C", path, *args], text=True).strip()


def check_sources():
    for repo in (GODOT, LEAN, SDK):
        if not (repo / ".git").exists():
            raise SystemExit(f"Initialize submodule {repo.name} first")
        expected = git(ROOT, "rev-parse", ":" + repo.relative_to(ROOT).as_posix())
        if git(repo, "rev-parse", "HEAD") != expected or git(repo, "status", "--porcelain"):
            raise SystemExit(f"Unpinned or modified checkout: {repo.name}")
    spec = json.loads((SDK / "dependencies.json").read_text(encoding="utf-8"))
    runtime = git(LEAN, "rev-parse", "HEAD")
    if runtime != spec["leanclr"]["commit"] or runtime != git(SDK, "rev-parse", "HEAD:extern/leanclr"):
        raise SystemExit("LeanCLR pin differs from the integration SDK")
    print(f"LeanCLR {runtime} matches the SDK. SDK targets Godot {spec['godot']['version']}.")
    if git(GODOT, "rev-parse", "HEAD") != "6b1d9928daae3867beddb1110a99468b4b09cf34":
        raise SystemExit("Recheck the adapter against the new Godot revision")


def check_export_patch():
    # Only refresh the three unchanged context lines in the Android hunk.
    raw = (SDK / "godot_patches/m0/export-policy.patch").read_bytes()
    context = raw.split(b"--- a/platform/android/export/export_plugin.cpp", 1)
    if len(context) != 2 or context[1].count(b".NET 9") != 2 or context[1].count(b"net9.0") != 1:
        raise SystemExit("Upstream export patch changed; review the Android hunk")
    adjusted = raw.replace(b".NET 9", b".NET 10").replace(b"net9.0", b"net10.0")
    edits = lambda patch: [s for s in patch.splitlines() if s.startswith((b"+", b"-"))]
    if edits(raw) != edits(adjusted):
        raise SystemExit("Refusing to change patch operations")
    subprocess.run(["git", "apply", "--check", "-"], cwd=GODOT, input=adjusted, check=True)
    print("M0 export patch passes dry run with .NET 10 context only.")


def check_callbacks():
    mono = GODOT / "modules/mono"
    header = (mono / "mono_gd/gd_mono_cache.h").read_text(encoding="utf-8")
    managed = (mono / "glue/GodotSharp/GodotSharp/Core/Bridge/ManagedCallbacks.cs").read_text(encoding="utf-8")
    native = re.findall(r"^\s*Func\w+\s+(\w+);", header, re.M)
    # UpdateScriptTrampolines spans several lines and contains nested delegates.
    fields = re.findall(r"public\s+delegate\*\s+unmanaged<[^;]+?>\s+(\w+);", managed)
    if native != fields or len(native) != 43:
        raise SystemExit("Unexpected native/managed callback names, order or count")
    backend = (SDK / "godot_patches/m1/leanclr_backend.cpp").read_text(encoding="utf-8")
    slots = re.findall(r"std::array<[^;]+?,\s*(\d+)>\s+method(?:s|_names)\{", backend)
    if slots != ["37", "37"]:
        raise SystemExit("SDK callback storage changed; reassess the 4.8 port")
    print(f"M1: {len(native)} callbacks match by name and order. SDK capacity: {slots[0]}.")
    print("Source inspection complete. Stock SDK export remains BLOCKED; no ABI test performed.")


if __name__ == "__main__":
    check_sources()
    check_export_patch()
    check_callbacks()
