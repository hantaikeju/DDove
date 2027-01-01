"""Probe Godot and LeanCLR separately in disposable Windows projects."""
import argparse
from pathlib import Path
import shutil
import subprocess
import tempfile
from xml.sax.saxutils import escape

import dotnet11
import godot
import leanclr

ROOT = godot.ROOT
SMOKE = ROOT / "Framework/Tests/Smoke"


def copy(src, dest):
    shutil.copytree(src, dest, ignore=shutil.ignore_patterns("bin", "obj", ".git", ".godot", "Output"))


def run(cmd, cwd, env, markers=(), **kwargs):
    p = subprocess.run(cmd, cwd=cwd, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                       encoding="utf-8", errors="replace", timeout=180, **kwargs)
    print(p.stdout, flush=True)
    missing = [token for token in markers if token not in p.stdout]
    if p.returncode or "ERROR:" in p.stdout or missing:
        raise RuntimeError(f"Failed {cmd}, exit={p.returncode}, missing={missing}")


def probe_lean(stage, env):
    leanrun = leanclr.OUT / "bin/Release/leanrun.exe"
    if not leanrun.is_file():
        raise RuntimeError("Run py -3 Tools/leanclr.py first")
    copy(leanclr.SRC / "src/tests/managed-net10" / leanclr.SMOKE, stage / "lean")
    project = stage / "lean" / (leanclr.SMOKE + ".csproj")
    text = project.read_text(encoding="utf-8-sig")
    project.write_text(text.replace("net10.0", "net11.0"), encoding="utf-8")
    run([dotnet11.EXE, "build", "-c", "Release", "-p:NuGetAudit=false"], project.parent, env)
    output = project.parent / "bin/Release/net11.0"
    bcl = dotnet11.HOME / "shared/Microsoft.NETCore.App" / dotnet11.RUNTIME
    run([leanrun, "-l", output, "-l", bcl, leanclr.SMOKE], stage, env, ["ok!"])


def probe_editor(editor, folder, env):
    # The Windows 4.8 headless editor can crash during import even with SDK 10.
    startup = subprocess.STARTUPINFO()
    startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    startup.wShowWindow = 0
    run([editor, "--path", folder, "--verbose", "--build-solutions", "--quit-after", "200"],
        folder, env, [f"Found .NET Sdk version '{dotnet11.VERSION}'", "dotnet.EXE build"],
        startupinfo=startup)
    print("DDOVE_EDITOR_BUILD_OK")


def probe_clients(stage, env, game, test, expect, build_editor):
    editor = godot.install()
    for adapter in ("Godot", "Luban"):
        copy(ROOT / "Framework/Adapters" / adapter, stage / "Framework/Adapters" / adapter)
    props = "Framework/Adapters/DDove.Runtime.props"
    shutil.copyfile(ROOT / props, stage / props)
    for name in ("Luban.Runtime", "GameFrameX.AssetSystem"):
        for entry in (ROOT / "ThirdParty" / name).iterdir():
            target = stage / "ThirdParty" / name / entry.name
            if entry.name == "Runtime":
                copy(entry, target)
            elif entry.name.startswith("LICENSE"):
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(entry, target)

    samples = {"Godot": ["DDOVE_GODOT_CSHARP_OK"],
               "Assets": ["DDOVE_UI_BINDINGS_OK", "DDOVE_UI_TWEEN_OK", "DDOVE_ASSET_OK"],
               "Luban/Client": ["DDOVE_LUBAN_OK"]}
    projects = {}
    for name, markers in samples.items():
        folder = stage / "Framework/Tests/Smoke" / name
        copy(SMOKE / name, folder)
        projects[folder] = markers
    if game:
        folder = stage / "Projects" / game.name / "Client"
        copy(game / "Client", folder)
        projects[folder] = []
    packages = (editor.parent / "GodotSharp/Tools/nupkgs").as_posix()
    nuget = ('<configuration><packageSources><clear/>'
             f'<add key="Godot" value="{escape(packages)}"/></packageSources></configuration>')
    (stage / "NuGet.Config").write_text(nuget, encoding="utf-8")
    for file in stage.rglob("NuGet.Config"):
        file.write_text(nuget, encoding="utf-8")

    for folder, markers in projects.items():
        proj, = folder.glob("*.csproj")
        if markers:
            script = folder / "Main.cs"
            text = script.read_text(encoding="utf-8-sig")
            pos = text.index("{", text.index("void _Ready()")) + 1
            trace = '\n        GD.Print("DDOVE_RUNTIME_", System.Environment.Version);'
            script.write_text(text[:pos] + trace + text[pos:], encoding="utf-8")
            markers.append("DDOVE_RUNTIME_" + dotnet11.RUNTIME)
        for mode in ("ExportRelease", "Debug"):
            run([dotnet11.EXE, "build", proj, "-c", mode, "--nologo"], folder, env)
        if markers:
            run([editor, "--headless", "--path", folder, "--quit-after", "240"], folder, env, markers)
            continue
        imported = game / "Client/.godot/imported"
        if imported.is_dir():
            copy(imported, folder / ".godot/imported")
        if build_editor:
            probe_editor(editor, folder, env)
        if test:
            run([editor, "--headless", "--path", folder, "--script", test.resolve(), "--quit-after", "300"],
                folder, env, [expect] if expect else [])
        else:
            print("Client build OK (game not started)", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--lean", action="store_true")
    parser.add_argument("--game", type=Path)
    parser.add_argument("--editor", action="store_true", help="Test Windows GUI editor build for --game")
    parser.add_argument("--test", type=Path)
    parser.add_argument("--expect")
    args = parser.parse_args()
    if (args.test or args.editor) and not args.game:
        parser.error("--test and --editor require --game")
    if (args.expect and not args.test) or (args.lean and args.game):
        parser.error("--expect requires --test, --lean runs separately")
    env = dotnet11.install()
    (ROOT / "Output").mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=ROOT / "Output", prefix="check11-") as temp:
        if args.lean:
            probe_lean(Path(temp), env)
        else:
            probe_clients(Path(temp), env, args.game, args.test, args.expect, args.editor)
        print("DDOVE_NET11_OK")
