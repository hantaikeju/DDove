"""Build the DDove Godot 4.8 / LeanCLR Windows x64 smoke player."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile
import tempfile

from check import GODOT, GODOT_REV, LEAN, ROOT, SDK, SDK_REV, verify

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT / "Tools"))
import assets
import godot
import leanclr
import luban
from player import smoke

PYTHON = sys.executable


def configure(net, spec):
    global OUT, SOURCE, MONO, BUILD, RUNTIME, AOT, TOOLS, LEAN, TFM, PROFILE, AOT_TFM
    OUT = ROOT / ("Output/LeanCLR.Godot" if net == "10" else "Output/LeanCLR.Godot11")
    SOURCE = OUT / "extern/godot"
    MONO = SOURCE / "modules/mono"
    BUILD = OUT / "build/m1"
    RUNTIME = BUILD / "runtime"
    AOT = OUT / "build/aottool"
    TOOLS = OUT / "tools"
    TFM = f"net{net}.0"
    PROFILE = f"coreclr-net{net}"
    AOT_TFM = "net8.0" if net == "10" else TFM
    if net == "10":
        leanclr.select_compatibility_sdk()
        return leanclr.runtime_dir()
    sys.path.insert(0, str(HERE.parent / "LeanCLR.Net11"))
    import net11
    bcl = net11.select_sdk()
    LEAN = net11.prepare()
    spec["leanclr"].update(profile="CORECLR_NET11", adapter=LEAN.parent.name)
    spec["corelib"] = dict(version=bcl.name, native_sha256=net11.SHA, wasm_sha256="")
    return bcl


def run(*args, **env):
    subprocess.run(args, cwd=ROOT, check=True, env={**os.environ, **env})


def unpack(repo, destination):
    # Git archives use the pinned tree, independent of local checkout line endings.
    with tempfile.TemporaryFile() as archive:
        subprocess.run(["git", "-C", repo, "-c", "core.autocrlf=false", "archive", "HEAD"],
                       stdout=archive, check=True)
        archive.seek(0)
        with tarfile.open(fileobj=archive, mode="r|") as files:
            for entry in files:
                if entry.isfile():
                    path = destination / entry.name
                    path.parent.mkdir(parents=True, exist_ok=True)
                    with files.extractfile(entry) as src, path.open("wb") as dst:
                        shutil.copyfileobj(src, dst)


def adapt(source, target, *changes):
    text = source.read_text(encoding="utf-8")
    for old, new, expected in changes:
        if text.count(old) != expected:
            raise ValueError(f"Review SDK change in {source.name}: {old}")
        text = text.replace(old, new)
    target.write_text(text, encoding="utf-8", newline="\n")


def prepare(spec, patch, table, libraries, sources, resources):
    # Keep SCons objects for subsequent builds, but never mix source revisions.
    marker = OUT / ".ddove-revisions"
    revisions = "\n".join([GODOT_REV, SDK_REV, spec["leanclr"]["commit"]])
    if not marker.exists():
        print("Extracting pinned Git snapshots and applying the Godot export policy...", flush=True)
        unpack(SDK, OUT)
        unpack(GODOT, SOURCE)
        subprocess.run(["git", "apply", "--directory=" + SOURCE.relative_to(ROOT).as_posix(), "-"],
                       cwd=ROOT, input=patch, check=True)
        marker.write_text(revisions, encoding="utf-8")
    elif marker.read_text(encoding="utf-8") != revisions:
        raise SystemExit(f"Move {OUT} aside before changing pinned revisions")
    subprocess.run(["git", "apply", "--reverse", "--check",
                    "--directory=" + SOURCE.relative_to(ROOT).as_posix(), "-"],
                   cwd=ROOT, input=patch, check=True)
    exporter = "godot_patches/m0/LeanClrM0Export.cs"
    adapt(SDK / exporter, MONO / "editor/GodotTools/GodotTools/Export/LeanClrM0Export.cs",
          (spec["godot"]["commit"], GODOT_REV, 1))
    spec["godot"] = dict(repository=spec["godot"]["repository"], version="4.8.stable", commit=GODOT_REV)
    (OUT / "dependencies.json").write_text(json.dumps(spec, indent=2), encoding="utf-8")
    # Godot 4.8 reports the native CowData layout. Pointer-size defaults are
    # incorrect on wasm32, including when resolving a C# script by its path.
    bootstrap = "managed/m1/Bootstrap.cs"
    init = "NativeFuncs.Initialize(functions, size);"
    adapt(SDK / bootstrap, OUT / bootstrap, (init, init + "\n                Marshaling.Initialize();", 1))
    backend = "godot_patches/m1/leanclr_backend.cpp"
    extra = []
    if TFM == "net11.0":
        check = 'String(manifest.get("godot_commit", ""))'
        extra.append((check, f'String(manifest.get("adapter", "")) != "{LEAN.parent.name}" || {check}', 1))
        for file, change in [("native/m1/CMakeLists.txt", ("CORECLR_NET10", "CORECLR_NET11", 1)),
                             ("tools/managed-info/ManagedInfo.csproj", ("net10.0", TFM, 1))]:
            adapt(SDK / file, OUT / file, change)
    adapt(SDK / backend, OUT / backend, *extra, (", 37>", f", {len(table)}>", 2),
          ("if constexpr (!std::is_void_v<R>) {",
           'static const bool trace = OS::get_singleton()->has_environment("DDOVE_TRACE_CALLBACKS");\n'
           '\t\tif (trace) { print_line(String("DDOVE_CALLBACK ") + method_names[Index]); }\n'
           '\t\tif constexpr (!std::is_void_v<R>) {', 1))
    adapt(SDK / "tools/prepare_m1_backend.py", TOOLS / "prepare_m1_backend.py",
          ("assert len(fields) == 37", f"assert len(fields) == {len(table)}", 1),
          ("unmanaged<(.*?)>", "unmanaged<([^;]*?)>", 1), ("net10.0", TFM, 2))
    changes = [("4.7.2.0", "4.8.0.0", 1), ("4.7.2-stable", "4.8-stable", 2), ("net10.0", TFM, 13)]
    # Record the assembly actually executing in the exported scene, in the copy only.
    copy_main = "    shutil.copyfile(source_file, game / source_file.name)"
    changes.append((copy_main, copy_main + """
main = game / 'Main.cs'
script = main.read_text(encoding='utf-8-sig')
pos = script.index('{', script.index('void _Ready()')) + 1
trace = '\\n        GD.Print("DDOVE_CORELIB_", typeof(object).Assembly.GetName().Version!.Major);'
main.write_text(script[:pos] + trace + script[pos:], encoding='utf-8')
""", 1))
    if libraries:
        anchor = '<Reference Include="DemoLogic">'
        refs = [f'<Reference Include="{dll.stem}"><HintPath>{dll.as_posix()}</HintPath></Reference>'
                for dll in libraries]
        for path in sources:
            if path.suffix == ".props":
                refs.append('</ItemGroup><PropertyGroup><DDoveUISceneRoot>{args.sample.as_posix()}</DDoveUISceneRoot>'
                            f'</PropertyGroup><Import Project="{path.as_posix()}" /><ItemGroup>')
            else:
                refs.append(f'<Compile Include="{path.as_posix()}" />')
        changes.append((anchor, "".join(refs) + anchor, 1))
        marker = "inputs.append(ROOT / 'managed/DemoLogic/Motion.cs')"
        files = [p.as_posix() for p in libraries + sources + resources]
        changes.append((marker, marker + f"\ninputs.extend(map(Path, {files!r}))", 1))
    adapt(SDK / "tools/prepare_m1_managed.py", TOOLS / "prepare_m1_managed.py", *changes)
    fixture = BUILD / "signature-fixture"
    fixture.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(HERE / "TrampolineSignatures.cs", fixture / "TrampolineSignatures.cs")


def build_managed(editor, bcl, table, sample):
    run(PYTHON, "-c", "import sys; sys.path.insert(0,sys.argv[1]); import build_assemblies; "
        "build_assemblies.generate_sdk_package_versions()", MONO / "build_scripts")
    for generator in ["glue/GodotSharp/Godot.SourceGenerators.Internal",
                      "editor/Godot.NET.Sdk/Godot.SourceGenerators"]:
        run("dotnet", "build", MONO / generator, "-c", "Debug", "--nologo")
    run(PYTHON, TOOLS / "prepare_m1_managed.py", "--godot-mono", editor.parent, "--sample", sample)
    run("dotnet", "build", LEAN / "src/leanaot/LeanAOT/LeanAOT.csproj", "-c", "Release",
        "--nologo", LEANCLR_OUT_ROOT=str(AOT))
    run("dotnet", AOT / "dotnet/LeanAOT/Release" / AOT_TFM / "LeanAOT.dll",
        "--leanaot-runtime-api-profile", PROFILE,
        "-d", BUILD / "signature-fixture/bin/Release" / TFM, "-d", bcl,
        "-a", "GodotSharpEditor", "-o", BUILD / "calli", "--calli-bridges-only")
    bridges = json.loads((BUILD / "calli/calli_bridges.json").read_text(encoding="utf-8"))
    sites = bridges["sites"]
    if (bridges["bridge_count"] != 93 or not sites or any(site["status"] != "generated" for site in sites)
            or not all(any(f"TrampolineSignatures::{kind}(" in site["method"] for site in sites)
                       for kind in ("Method", "Property", "Signal"))):
        raise ValueError("Missing or unsupported unmanaged call sites")
    run(PYTHON, TOOLS / "prepare_m1_backend.py")
    generated = (MONO / "leanclr_backend_callbacks.inc").read_text(encoding="utf-8")
    for index, (field, count) in enumerate(table.items()):
        method = field.split("_", 1)[1]
        line = next(s for s in generated.splitlines() if f"!bind({index}, " in s)
        if f'"{method}", {count})' not in line or f"callbacks.{field} = Callback<{index}," not in generated:
            raise ValueError(f"Incorrect generated binding: {field}")
    print(f"Verified {len(table)} bindings and {bridges['bridge_count']} calli bridges.", flush=True)


def build_native():
    cmake = leanclr.cmake_path()
    run(cmake, "-S", OUT / "native/m1", "-B", RUNTIME, "-A", "x64", f"-DLEANCLR_SOURCE_DIR={LEAN}")
    run(cmake, "--build", RUNTIME, "--config", "Release", "--parallel", "4")
    run(PYTHON, "-m", "SCons", "-C", SOURCE, "platform=windows", "target=template_release",
        "arch=x86_64", "module_mono_enabled=yes", "modules_enabled_by_default=no",
        "module_gdscript_enabled=yes", "module_freetype_enabled=yes", "module_svg_enabled=yes",
        "module_text_server_fb_enabled=yes", "module_godot_physics_2d_enabled=yes",
        "vulkan=no", "opengl3=yes", "d3d12=no", "accesskit=no", "angle=no", "debug_symbols=no",
        "optimize=none", "lto=none", "extra_suffix=leanclr_m1", "-j", str(min(12, os.cpu_count() or 1)),
        LEANCLR_GODOT_RUNTIME=str(RUNTIME), LEANCLR_GODOT_SOURCE=str(LEAN))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--assets", action="store_true", help="Build and run AssetSmoke with GameFrameX")
    modes.add_argument("--luban", action="store_true", help="Build and run the Luban table sample")
    parser.add_argument("--net", choices=["10", "11"], default="10", help="LeanCLR publication runtime")
    args = parser.parse_args()
    if os.name != "nt":
        raise SystemExit("This smoke player targets Windows x64")
    os.environ["PYTHONUTF8"] = "1"
    os.environ["PYTHONPATH"] = str(ROOT / ".local/scons")
    run(PYTHON, "-c", "import SCons, zstandard")
    spec, patch, table = verify()
    bcl = configure(args.net, spec)
    editor = godot.install()
    if subprocess.check_output([editor, "--headless", "--version"], text=True).strip() != godot.VERSION:
        raise SystemExit("Godot editor version mismatch")
    sample = godot.SAMPLE
    libraries, sources, resources = [], [], []
    if args.assets or args.luban:
        projects = [HERE.parent / "Godot/Assets/DDove.Assets.csproj"]
        if args.luban:
            sample = luban.SAMPLE / "Client"
            run(PYTHON, ROOT / "Tools/luban.py", sample.parent, "--check")
            projects.append(HERE.parent / "Luban/DDove.Luban.csproj")
            resources.append(sample / "Assets/Config/Tables.tres")
            sources = [HERE.parent / "Godot/Luban/LubanAssets.cs", *sorted((sample / "Generated/Luban").rglob("*.cs"))]
        else:
            sample = assets.SAMPLE
            ui = HERE.parent / "Godot/UI"
            sources = [ui / "UI.props"]
            resources.extend([ui / "UITweens.cs", ui / "Generator/SceneBindings.cs",
                              ui / "Generator/DDove.UI.Generator.csproj"])
        for project in projects:
            run("dotnet", "build", project, "-c", "Release", "--nologo")
            libraries.append(project.parent / "bin/Release" / TFM / (project.stem + ".dll"))
    prepare(spec, patch, table, libraries, sources, resources)
    build_managed(editor, bcl, table, sample)
    build_native()
    smoke(OUT, spec, editor, bcl, sample)


if __name__ == "__main__":
    main()
