"""Build a client from an explicit allowlist, using the prepared DDove .NET 10 bridge."""
import json
from pathlib import Path
import re
import shutil
import subprocess
from xml.sax.saxutils import escape

from check import ROOT, GODOT_REV, verify
from player import leanclr_project, stage_runtime

ADAPTERS = Path(__file__).resolve().parents[1]
OUT = ROOT / "Output/LeanCLR.Godot"
MANAGED = OUT / "build/m1/managed"
SHARP = MANAGED / "GodotSharp/bin/Release/net10.0/GodotSharp.dll"
GENERATOR = OUT / "extern/godot/modules/mono/editor/Godot.NET.Sdk/Godot.SourceGenerators/bin/Debug/netstandard2.0/Godot.SourceGenerators.dll"
INSPECTOR = OUT / "tools/managed-info/bin/Release/net10.0/ManagedInfo.dll"
WINDOWS = OUT / "extern/godot/bin/godot.windows.template_release.x86_64.leanclr_m1.mono.exe"
FONT = ROOT / "Engine/Godot/thirdparty/fonts"
FALLBACK = "Fonts/DroidSansFallback.woff2"


def check_bridge():
    upstream, _, _ = verify()
    for path in (OUT / "dependencies.json", SHARP, INSPECTOR, GENERATOR,
                 OUT / "build/m1/calli/calli_bridges.json"):
        if not path.is_file():
            raise ValueError(f"Missing {path}. Run Framework/Adapters/LeanCLR.Godot/build.py --assets")
    spec = json.loads((OUT / "dependencies.json").read_text(encoding="utf-8"))
    if (spec["godot"]["commit"] != GODOT_REV or spec["leanclr"] != upstream["leanclr"]
            or spec["corelib"] != upstream["corelib"]):
        raise ValueError("Rebuild the .NET 10 bridge for the current engine pins")
    return spec


def validate(client, data):
    allowed = {"scripts", "code", "resources", "luban", "fallbackFont", "packs", "sharedPack", "windowsPacks"}
    if not isinstance(data, dict) or data.keys() - allowed or type(data.get("luban", False)) is not bool:
        raise ValueError("Invalid package.json options")
    scripts = data.get("scripts")
    if not isinstance(scripts, dict) or not scripts:
        raise ValueError("Declare at least one published C# script")
    for name in scripts.values():
        if not re.fullmatch(r"[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*", name):
            raise ValueError(f"Invalid C# type {name}")
    resources = data["resources"]
    code = data.get("code", [])
    if not isinstance(resources, list) or not isinstance(code, list):
        raise ValueError("Expected lists of client files")
    paths = ["project.godot", *scripts, *code, *resources]
    if len({p.casefold() for p in paths}) != len(paths):
        raise ValueError("Duplicate package input")
    for p in paths:
        if (not re.fullmatch(r"[\w /.-]+", p) or any(not s or s.startswith(".") or s.strip(" .") != s
                                                    for s in p.split("/"))
                or not (client / p).resolve().is_relative_to(client) or not (client / p).is_file()):
            raise ValueError(f"Invalid or missing client input {p}")
    for p in [*scripts, *code]:
        if not p.endswith(".cs"):
            raise ValueError(f"Expected C# source {p}")
    published = set(resources) | scripts.keys()
    for p in resources:
        if p.endswith((".tscn", ".tres")):
            text = (client / p).read_text(encoding="utf-8-sig")
            for ref in re.findall(r'^\s*\[ext_resource\s+[^\n]*?\bpath="res://([^"]+)"', text, re.M):
                if ref not in published:
                    raise ValueError(f"{p} references undeclared client input {ref}")
        if not p.endswith((".tscn", ".tres", ".svg", ".png", ".webp", ".jpg", ".woff2", ".ttf", ".ogg", ".wav", ".mp3")):
            raise ValueError(f"Unsupported resource {p}")
    project = (client / "project.godot").read_text(encoding="utf-8-sig")
    main = re.search(r'^run/main_scene="res://([^"]+)"', project, re.M)
    if not main or not main[1].endswith(".tscn") or main[1] not in resources or 'config_version=5' not in project:
        raise ValueError("Include run/main_scene by res:// path in resources")
    if data.get("fallbackFont") and FALLBACK in resources:
        raise ValueError(f"Reserved fallbackFont path {FALLBACK}")
    for scene, key in data.get("fallbackFont", {}).items():
        if scene not in resources or not scene.endswith(".tscn") or not re.fullmatch(r"\w+", key):
            raise ValueError("Invalid fallbackFont scene or SystemFont id")
    groups = data.get("packs", [])
    if not isinstance(groups, list) or any(not isinstance(g, list) or not g for g in groups):
        raise ValueError("Expected nonempty pack groups")
    if type(data.get("windowsPacks", False)) is not bool or (data.get("windowsPacks") and not groups):
        raise ValueError("windowsPacks requires a boolean and at least one pack group when enabled")
    packable = set(resources) - {main[1]}
    if data.get("fallbackFont"):
        packable.add(FALLBACK)
    seen = set()
    for group in groups:
        for path in group:
            if not isinstance(path, str) or not path.startswith("res://") or path[6:] not in packable or path in seen:
                raise ValueError(f"Invalid or duplicate pack resource {path}")
            seen.add(path)
    if "sharedPack" in data:
        shared = data["sharedPack"]
        if not isinstance(shared, str) or not shared.endswith(".tscn") or shared not in seen:
            raise ValueError("sharedPack must name a packed session scene")
    return paths


def copy(src, dst):
    dst.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(src, dst)


def compile_client(work, client, data):
    def build(project):
        subprocess.run(["dotnet", "build", project, "-c", "Release", "--nologo", "-v:q",
                        "-p:NuGetAudit=false", "-p:DDoveLeanCLR=1", "-p:DDoveLeanTarget=net10.0"],
                       check=True, timeout=240, cwd=ROOT)

    def reference(path):
        return f'<Reference Include="{path.stem}"><HintPath>{escape(path.as_posix())}</HintPath></Reference>'

    gp, bs = work / "Gameplay", work / "Bootstrap"
    bs.mkdir()
    libraries = [ADAPTERS / "Godot/Assets/DDove.Assets.csproj"]
    if data.get("luban"):
        libraries.append(ADAPTERS / "Luban/DDove.Luban.csproj")
        copy(ADAPTERS / "Godot/Luban/LubanAssets.cs", gp / "DDove/LubanAssets.cs")
    for project in libraries:
        build(project)
    for path in [*data["scripts"], *data.get("code", []), *data["resources"]]:
        if path.endswith((".cs", ".tscn")):
            copy(client / path, gp / path)
    output = Path("bin/Release/net10.0")
    refs = [SHARP, *(p.parent / output / (p.stem + ".dll") for p in libraries)]
    props = '<TargetFramework>net10.0</TargetFramework><AllowUnsafeBlocks>true</AllowUnsafeBlocks>'
    (gp / "Gameplay.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
 <PropertyGroup>{props}<GodotProjectDir>{escape(gp.as_posix())}/</GodotProjectDir></PropertyGroup>
 <ItemGroup><CompilerVisibleProperty Include="GodotProjectDir" />
 {''.join(map(reference, refs))}
 <Analyzer Include="{escape(GENERATOR.as_posix())}"/></ItemGroup>
 <Import Project="{escape(ADAPTERS.as_posix())}/Godot/UI/UI.props"/>
</Project>""", encoding="utf-8")
    build(gp / "Gameplay.csproj")
    source = (OUT / "managed/m1/Bootstrap.cs").read_text(encoding="utf-8")
    if "Marshaling.Initialize();" not in source:
        raise ValueError("Rebuild the bridge with Wasm32 marshaling support")
    (bs / "Bootstrap.cs").write_text(source, encoding="utf-8")
    registrations = [
        f'Godot.Bridge.ScriptManagerBridge.RegisterPublishedScript(typeof(global::{name}), '
        f'"res://{path}", () => new global::{name}());' for path, name in data["scripts"].items()]
    (bs / "Registration.cs").write_text(
        "namespace LeanClr { public static partial class Bootstrap { static partial void RegisterScripts() {\n"
        + "\n".join(registrations) + "\n} } }", encoding="utf-8")
    game_dll = gp / output / "Gameplay.dll"
    (bs / "Bootstrap.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
 <PropertyGroup>{props}<AssemblyName>LeanClr.Bootstrap</AssemblyName></PropertyGroup>
 <ItemGroup>{reference(SHARP)}{reference(game_dll)}</ItemGroup>
</Project>""", encoding="utf-8")
    build(bs / "Bootstrap.csproj")
    return [bs / output / "LeanClr.Bootstrap.dll", game_dll, *(gp / output / p.name for p in refs)]


def stage(work, client, data, editor, spec, bcl, web):
    roots = compile_client(work, client, data)
    game, imports = work / "stage", work / "imports"
    game.mkdir()
    project = (client / "project.godot").read_text(encoding="utf-8-sig")
    project = leanclr_project(project)
    project, count = re.subn(r'^project/assembly_name="[^"]+"', 'project/assembly_name="Gameplay"', project, flags=re.M)
    if count != 1:
        raise ValueError("Expected one project/assembly_name")
    (game / "project.godot").write_text(project + '\n[physics]\n3d/physics_engine="Dummy"\n', encoding="utf-8")
    for path in data["scripts"]:
        (game / path).parent.mkdir(parents=True, exist_ok=True)
        (game / path).touch()
    fonts = data.get("fallbackFont", {})
    if fonts:
        copy(FONT / "DroidSansFallback.woff2", imports / FALLBACK)
        copy(FONT / "LICENSE.DroidSans.txt", game / "Fonts/LICENSE.DroidSans.txt")
    for path in data["resources"]:
        if path.endswith((".tscn", ".tres")):
            copy(client / path, game / path)
            if path in fonts:
                scene = game / path
                text = scene.read_text(encoding="utf-8-sig")
                key = fonts[path]
                pattern = rf'^\[sub_resource type="SystemFont" id="{key}"\]\n(?:[^\[\n].*\n|\n)*'
                text, n = re.subn(pattern, f'[ext_resource type="FontFile" path="res://{FALLBACK}" id="ddove_font"]\n\n',
                                  text, flags=re.M)
                if n != 1 or f'SubResource("{key}")' not in text:
                    raise ValueError(f"SystemFont preset no longer matches {path}")
                scene.write_text(text.replace(f'SubResource("{key}")', 'ExtResource("ddove_font")'), encoding="utf-8")
        else:
            copy(client / path, imports / path)
            meta = client / (path + ".import")
            if meta.is_file():
                if not meta.resolve().is_relative_to(client):
                    raise ValueError("Import metadata outside client")
                text = meta.read_text(encoding="utf-8-sig")
                if not web and path.endswith((".svg", ".png", ".jpg", ".webp")):
                    text = text.replace("compress/mode=0", "compress/mode=3")
                (imports / (path + ".import")).write_text(text, encoding="utf-8")
    if imports.exists():
        (imports / "project.godot").write_text('config_version=5\n[application]\nconfig/name="Import"\n')
        subprocess.run([editor, "--headless", "--path", imports, "--import"], check=True, timeout=180)
        for path in [*data["resources"], *([FALLBACK] if fonts else [])]:
            if path.endswith((".tscn", ".tres")):
                continue
            meta = path + ".import"
            copy(imports / meta, game / meta)
            targets = re.findall(r'^path(?:\.[^=]+)?="res://(\.godot/imported/[^/\\:"]+)"',
                                 (imports / meta).read_text(encoding="utf-8"), re.M)
            if not targets:
                raise ValueError(f"Missing imported data for {path}")
            for target in targets:
                copy(imports / target, game / target)
    (game / ".godot").mkdir(exist_ok=True)
    (game / ".godot/global_script_class_cache.cfg").write_text("list=[]\n")
    manifest = stage_runtime(OUT, spec, bcl, game, INSPECTOR, roots, web=web, assets=True, luban=data.get("luban"))
    (game / ".leanclr/manifest.json").write_text(json.dumps(manifest), encoding="utf-8")
    return game, manifest
