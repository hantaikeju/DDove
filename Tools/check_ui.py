"""Check scene-only rebuilds in an isolated project with no running editor."""
from pathlib import Path
import subprocess
import tempfile
from xml.sax.saxutils import escape

import godot


def build(project):
    subprocess.run(["dotnet", "build", "--nologo"], cwd=project, timeout=120, check=True)
    files = list((project / "obj").rglob("*.UI.g.cs"))
    if len(files) != 1:
        raise RuntimeError(f"Expected one generated layout, found: {files}")
    return files[0].read_text(encoding="utf-8-sig")


def main():
    api = godot.install().parent / "GodotSharp/Api/Debug/GodotSharp.dll"
    targets = godot.ROOT / "Framework/Adapters/DDove.Runtime.props"
    props = godot.ROOT / "Framework/Adapters/Godot/UI/UI.props"
    with tempfile.TemporaryDirectory(prefix="DDove UI ") as tmp:
        project = Path(tmp)
        (project / "Bindings.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
  </PropertyGroup>
  <Import Project="{escape(targets.as_posix())}" />
  <ItemGroup>
    <Reference Include="GodotSharp" HintPath="{escape(api.as_posix())}" />
  </ItemGroup>
  <Import Project="{escape(props.as_posix())}" />
</Project>""", encoding="utf-8")
        scripts = project / "Scripts"
        scripts.mkdir()
        (scripts / "Window.cs").write_text("""namespace Game.Views;
public partial class Window : Godot.Control
{
    public Godot.Button Action => UI.Button;
    public Godot.Label Caption => UI._1_label;
    public Godot.Label Keyword => UI.@class;
}
""", encoding="utf-8")
        scene = project / "Layout.tscn"
        text = """[gd_scene format=3]
[ext_resource type="Script" uid="uid://demo" path="res://Scripts/Window.cs" id="1"]
[node name="Panel" type="Control"]
script = ExtResource("1")
[node name="Content" type="Control" parent="."]
[node name="Button" type="Button" parent="."]
unique_name_in_owner = true
[node name="1 label" type="Label" parent="."]
unique_name_in_owner = true
[node name="class" type="Label" parent="."]
unique_name_in_owner = true
[node name="Old" type="Label" parent="."]
unique_name_in_owner = true
[node name="New" type="Label" parent="."]
unique_name_in_owner = false
[node name="Decoration" type="Label" parent="Button"]
text = "unique_name_in_owner = true"
[node name="Timer" type="Timer" parent="."]
unique_name_in_owner = true
"""
        scene.write_text(text, encoding="utf-8")
        first = build(project)
        if ('"Button"' not in first or '"Old"' not in first or
                any(path in first for path in ('"Content"', '"New"', '"Button/Decoration"', '"Timer"'))):
            raise RuntimeError("Unexpected initial bindings")
        moved = text.replace('type="Button" parent="."', 'type="Button" parent="Content"')
        moved = moved.replace('unique_name_in_owner = true\n[node name="New"', '[node name="New"')
        scene.write_text(moved.replace('unique_name_in_owner = false', 'unique_name_in_owner = true'),
                         encoding="utf-8")
        second = build(project)
        if '"Content/Button"' not in second or '"New"' not in second or '"Old"' in second:
            raise RuntimeError("Bindings were stale after changing only the scene")
        if (project / "bin/Debug/net10.0/DDove.UI.Generator.dll").exists():
            raise RuntimeError("Editor generator copied to the game")
        # Removing every marker must remove UI even if a previous build emitted it.
        scene.write_text(text.replace("unique_name_in_owner = true", ""), encoding="utf-8")
        missing = subprocess.run(["dotnet", "build", "--nologo"], cwd=project, timeout=120,
                                 stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        if missing.returncode == 0 or b"CS0103" not in missing.stdout or b"UI" not in missing.stdout:
            raise RuntimeError("Unmarked layout still exposes UI or failed unexpectedly")
        # A second layout cannot safely reuse the first layout's node paths.
        (scripts / "Window.cs").write_text(
            "namespace Game.Views; public partial class Window : Godot.Control {}",
            encoding="utf-8")
        (project / "Other.tscn").write_text(text, encoding="utf-8")
        result = subprocess.run(["dotnet", "build", "--nologo"], cwd=project, timeout=120,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, check=True)
        if b"DDUI001" not in result.stdout:
            raise RuntimeError("Missing warning for multiple layouts sharing a script")
        print("DDOVE_UI_REBUILD_OK")


if __name__ == "__main__":
    main()
