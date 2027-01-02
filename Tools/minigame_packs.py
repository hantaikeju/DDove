"""Build a local bootstrap and content-addressed data packs from a staged LeanCLR project."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

import godot

PACKER = godot.ROOT / "Framework/Adapters/LeanCLR.Godot/pack.gd"


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def partition(stage, groups, *, shared=None, native=False):
    stage = stage.resolve()
    files = {p.relative_to(stage).as_posix() for p in stage.rglob("*") if p.is_file()}
    if not {"project.godot", ".leanclr/manifest.json"} <= files:
        raise ValueError("Expected a staged LeanCLR game, not a client source directory")
    if any(not (stage / f).resolve().is_relative_to(stage) for f in files):
        raise ValueError("Staged file outside game tree")
    manifest = json.loads((stage / ".leanclr/manifest.json").read_text(encoding="utf-8"))
    expected = ("native", 64) if native else ("wasm", 32)
    if (manifest["target"], manifest["pointer_bits"]) != expected:
        raise ValueError(f"Expected a {expected[0]} {expected[1]}-bit runtime")
    project = (stage / "project.godot").read_text(encoding="utf-8-sig")
    main = re.search(r'^run/main_scene="([^"]+)"', project, re.M)
    remaining = files.copy()
    parts = []
    for group in groups:
        selected = set()
        for path in group:
            if not path.startswith("res://") or "\\" in path or any(
                    not s or s.startswith(".") for s in path[6:].split("/")):
                raise ValueError(f"Invalid resource path {path}")
            name = path[6:]
            if main and path == main[1]:
                raise ValueError("The startup scene must remain in boot.pck")
            if name.endswith((".tscn", ".tres")) and name in files:
                selected.add(name)
            elif name + ".import" in files:
                meta = name + ".import"
                text = (stage / meta).read_text(encoding="utf-8")
                targets = re.findall(r'^path(?:\.[^=]+)?="res://(\.godot/imported/[^/"]+\.(?:ctex|fontdata|sample|oggvorbisstr|mp3str))"$', text, re.M)
                if not targets or not set(targets) <= files:
                    raise ValueError(f"Missing or unsupported import for {path}")
                selected.update([meta, *targets])
            else:
                raise ValueError(f"Only staged .tscn, .tres and supported Godot imports can be split: {path}")
        if not selected <= remaining:
            raise ValueError("Overlapping groups must be merged")
        remaining -= selected
        parts.append((group, selected))
    # The startup scene can only see boot. After the session scene is mounted,
    # its dependencies are shared for the lifetime of that instance.
    owner = {path: i for i, (group, _) in enumerate(parts) for path in group}
    if shared is not None and (shared not in owner or not shared.endswith(".tscn")):
        raise ValueError("Missing shared session scene")
    shared_owner = owner.get(shared)
    for name in files:
        if not name.endswith((".tscn", ".tres")):
            continue
        text = (stage / name).read_text(encoding="utf-8-sig")
        for target in re.findall(r'^\s*\[ext_resource\s+[^\n]*?\bpath="(res://[^"]+)"', text, re.M):
            source = owner.get("res://" + name)
            if target not in owner or owner[target] == source:
                continue
            if source is not None and owner[target] == shared_owner:
                continue
            raise ValueError(f"{name} references separately unloadable {target}. Keep together or put dependency in boot.")
    return remaining, parts


def build(stage, output, groups, *, previous=None, editor=None, shared=None, native=False):
    if output.is_relative_to(stage):
        raise ValueError("Output must be outside the staged game")
    bootstrap, parts = partition(stage, groups, shared=shared, native=native)
    cdn = output / ("Packs" if native else "cdn")
    cdn.mkdir(parents=True, exist_ok=True)
    editor = editor or godot.install()
    baseline = {}
    if previous:
        try:
            baseline = json.loads((previous / "inputs.json").read_text(encoding="utf-8"))
            if not isinstance(baseline, dict):
                baseline = {}
        except (ValueError, OSError):
            pass
    inputs = {}
    reused = 0
    policy = [godot.VERSION, digest(PACKER), digest(Path(__file__))]

    def pack(target, files):
        subprocess.run([editor, "--headless", "--script", PACKER, "--", stage, target, *sorted(files)],
                       check=True, cwd=output, timeout=90)

    with tempfile.TemporaryDirectory(dir=output) as temp:
        work = Path(temp)
        routes = {}
        for group, files in parts:
            part = work / "part.pck"
            content = [(f, digest(stage / f)) for f in sorted(files)]
            fingerprint = hashlib.sha256(json.dumps([policy, content]).encode()).hexdigest()
            key = baseline.get(fingerprint)
            if previous and isinstance(key, str) and re.fullmatch("[0-9a-f]{64}", key):
                source = previous / "cdn" / (key + ".pck")
                if source.is_file() and digest(source) == key:
                    shutil.copyfile(source, part)
            if part.exists() and digest(part) == key:
                reused += 1
                print("Reuse", key)
            else:
                part.unlink(missing_ok=True)
                pack(part, files)
                key = digest(part)
            inputs[fingerprint] = key
            size = part.stat().st_size
            if size > 8 * 1024 * 1024:
                raise ValueError(f"Split data pack into smaller groups (8 MiB test budget): {group}")
            part.replace(cdn / (key + ".pck"))
            for path in group:
                routes[path] = {"hash": key, "size": size}
            print(f"{key}  {size} bytes  {group}")
        if native:
            # Anchor local sidecar hashes in Game.pck, not the writable file index.
            index_path = ".leanclr/packs.list"
            (stage / index_path).write_text("".join(
                f"{item['hash']} {path}\n" for path, item in sorted(routes.items())), encoding="utf-8")
            bootstrap.add(index_path)
        boot = work / "boot.pck"
        pack(boot, bootstrap)
        index = {"bootstrap": digest(boot), "routes": routes}
        (work / "packs.json").write_text(json.dumps(index, indent=2), encoding="utf-8")
        boot.replace(output / ("Game.pck" if native else "boot.pck"))
        (work / "packs.json").replace(output / "packs.json")
        if not native:
            (output / "inputs.json").write_text(json.dumps(inputs, indent=2), encoding="utf-8")
    if not native:
        print("Bootstrap and index stay local. Only cdn/*.pck are distribution candidates.")
    return {"rebuilt": len(parts) - reused, "reused": reused}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("stage", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--pack", nargs="+", action="append", required=True, metavar="res://path")
    args = parser.parse_args()
    build(args.stage.resolve(), args.output.resolve(), args.pack)
