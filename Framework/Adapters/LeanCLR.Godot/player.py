"""Package a smoke test and exercise the actual LeanCLR player."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

from check import LEAN, SDK, ROOT

HERE = Path(__file__).resolve().parent
READY = "LEANCLR_GODOT_READY backend=LeanCLR script_language=CSharpScript"
SUCCESS = "DDOVE_GODOT_CSHARP_OK"
LUBAN_SUCCESS = "DDOVE_LUBAN_OK"
BINDINGS_SUCCESS = "DDOVE_UI_BINDINGS_OK"
UI_SUCCESS = "DDOVE_UI_TWEEN_OK"
ASSET_SUCCESS = "DDOVE_ASSET_OK res://Marker.tscn"
CALLBACKS = ("UpdateScriptTrampolines", "CallViaTrampoline", "SetViaTrampoline",
             "GetViaTrampoline", "RaiseEventSignalViaTrampoline", "CallStaticWithTrampoline")


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def sample_name(sample):
    # Keep executable and pack names aligned with the C# project, independent of its folder.
    project, = sample.glob("*.csproj")
    return project.stem


def stage(out, spec, bcl, sample, game):
    name = sample_name(sample)
    build = out / "build/m1"
    inputs = json.loads((build / "managed-inputs.json").read_text(encoding="utf-8"))
    if inputs["sample"] != str(sample) or any(sha(Path(p)) != h for p, h in inputs["sources"].items()):
        raise ValueError("Sample changed during the build")
    project = (sample / "project.godot").read_text(encoding="utf-8")
    project = project.replace(f'assembly_name="{name}"', 'assembly_name="Gameplay"')
    project += '\n[physics]\n3d/physics_engine="Dummy"\n'
    (game / "project.godot").write_text(project, encoding="utf-8")
    shutil.copyfile(sample / "Main.tscn", game / "Main.tscn")
    # The SDK registers res://Main.cs from Gameplay.dll. Ship no C# source.
    (game / "Main.cs").touch()
    (game / ".godot").mkdir()
    (game / ".godot/global_script_class_cache.cfg").write_text("list=[]\n", encoding="utf-8")
    inspector = out / "tools/managed-info/bin/Release/net10.0/ManagedInfo.dll"
    roots = [build / f"managed/{project}/bin/Release/net10.0/{name}.dll"
             for project, name in [("Bootstrap", "LeanClr.Bootstrap"), ("Gameplay", "Gameplay"),
                                   ("GodotSharp", "GodotSharp")]]
    if name in ("AssetSmoke", "LubanSmoke"):
        roots.append(build / "managed/Gameplay/bin/Release/net10.0/DDove.Assets.dll")
    if name == "AssetSmoke":
        for file in ("Marker.tscn", "Icon.tres", "Badge.tres"):
            shutil.copyfile(sample / file, game / file)
    if name == "LubanSmoke":
        roots.append(build / "managed/Gameplay/bin/Release/net10.0/DDove.Luban.dll")
        config = Path("Assets/Config/Tables.tres")
        (game / config.parent).mkdir(parents=True)
        shutil.copyfile(sample / config, game / config)
    closure = json.loads(subprocess.check_output(["dotnet", inspector, bcl, *roots]))
    payload = game / ".leanclr"
    payload.mkdir()
    files = []

    def include(path, name):
        shutil.copyfile(path, payload / name)
        files.append(dict(path="res://.leanclr/" + name, source=name, sha256=sha(payload / name)))

    for item in closure:
        include(item["path"], item["name"] + ".dll.bytes")
        if files[-1]["sha256"] != item["sha256"]:
            raise ValueError("Assembly changed during staging")
    if name == "LubanSmoke":
        include(ROOT / "ThirdParty/Luban.Runtime/LICENSE", "Luban-LICENSE.txt")
    if name in ("AssetSmoke", "LubanSmoke"):
        include(ROOT / "ThirdParty/GameFrameX.AssetSystem/LICENSE.md", "GameFrameX.AssetSystem-LICENSE.md")
    dotnet = bcl.parents[2]
    for path, name in [(LEAN / "LICENSE", "LeanCLR-LICENSE.txt"), (SDK / "LICENSE", "SDK-LICENSE.txt"),
                       (out / "extern/godot/LICENSE.txt", "Godot-LICENSE.txt"),
                       (out / "extern/godot/COPYRIGHT.txt", "Godot-COPYRIGHT.txt"),
                       (dotnet / "LICENSE.txt", "DotNET-LICENSE.txt"),
                       (dotnet / "ThirdPartyNotices.txt", "DotNET-ThirdPartyNotices.txt")]:
        include(path, name)
    return dict(phase="M1-windows-demo", runtime_ready=True, target="native",
                godot_commit=spec["godot"]["commit"], leanclr_commit=spec["leanclr"]["commit"],
                pointer_bits=64, real_bits=32, calli_sha256=sha(build / "calli/calli_bridges.json"),
                files=files)


def verify_player(code, output, reject, assets=False, luban=False):
    success = LUBAN_SUCCESS if luban else ASSET_SUCCESS if assets else SUCCESS
    lines = output.splitlines()
    if reject:
        if (code != 78 or "LEANCLR_PUBLICATION_REJECTED" not in output
                or READY in lines or success in lines):
            raise RuntimeError("Player did not reject an incompatible manifest before initialization")
        return
    if (code or "ERROR:" in output or READY not in lines or success not in lines
            or lines.index(READY) >= lines.index(success)):
        raise RuntimeError("LeanCLR did not run the C# scene successfully")
    if assets and (BINDINGS_SUCCESS not in lines or UI_SUCCESS not in lines or not
                   lines.index(READY) < lines.index(BINDINGS_SUCCESS) < lines.index(UI_SUCCESS) < lines.index(success)):
        raise RuntimeError("UI binding and tween checks did not run before the asset checks")
    callbacks = ("CallViaTrampoline", "FrameCallback", "OnGodotShuttingDown") if assets or luban else CALLBACKS
    for callback in callbacks:
        if "DDOVE_CALLBACK " + callback not in lines:
            raise RuntimeError(f"Missing Godot 4.8 callback: {callback}")


def smoke(out, spec, editor, bcl, sample):
    name = sample_name(sample)
    template = out / "extern/godot/bin/godot.windows.template_release.x86_64.leanclr_m1.mono.exe"
    with tempfile.TemporaryDirectory(dir=out) as temp:
        game = Path(temp) / "game"
        game.mkdir()
        manifest = stage(out, spec, bcl, sample, game)
        for reject in (True, False):
            target = Path(temp) / "incompatible" if reject else out / "win64"
            target.mkdir(exist_ok=True)
            shutil.copyfile(template, target / f"{name}.exe")
            console = target / f"{name}.console.exe"
            shutil.copyfile(template.with_suffix(".console.exe"), console)
            data = dict(manifest, godot_commit="0" * 40) if reject else manifest
            (game / ".leanclr/manifest.json").write_text(json.dumps(data), encoding="utf-8")
            files = sorted(p.relative_to(game).as_posix() for p in game.rglob("*") if p.is_file())
            subprocess.run([editor, "--headless", "--script", HERE / "pack.gd", "--",
                            game, target / f"{name}.pck", *files], check=True, timeout=60, cwd=out)
            result = subprocess.run([console, "--headless", "--quit-after", "180"], cwd=target,
                                    env=dict(os.environ, DDOVE_TRACE_CALLBACKS="1"),
                                    stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                    encoding="utf-8", errors="replace", timeout=60)
            print(result.stdout)
            verify_player(result.returncode, result.stdout, reject, assets=name == "AssetSmoke", luban=name == "LubanSmoke")
    print(f"Verified Windows x64 player: {console}")
