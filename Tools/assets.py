"""Build and exercise GameFrameX against both a project and a separate Godot pack."""
from pathlib import Path
import shutil
import subprocess
import tempfile

import godot

SAMPLE = godot.ROOT / "Framework/Samples/AssetSmoke"
PACKER = godot.ROOT / "Framework/Adapters/LeanCLR.Godot/pack.gd"


def verify(editor, expected, *args):
    result = subprocess.run([editor, "--headless", "--path", SAMPLE, "--quit-after", "180", *args],
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            encoding="utf-8", errors="replace", timeout=60)
    print(result.stdout)
    if (result.returncode or "ERROR:" in result.stdout
            or "DDOVE_UI_BINDINGS_OK" not in result.stdout.splitlines()
            or "DDOVE_UI_TWEEN_OK" not in result.stdout.splitlines()
            or f"DDOVE_ASSET_OK res://{expected}" not in result.stdout.splitlines()):
        raise RuntimeError(f"Asset check failed for {expected} (exit {result.returncode})")


def main():
    editor = godot.install()
    if subprocess.check_output([editor, "--headless", "--version"], text=True).strip() != godot.VERSION:
        raise SystemExit("Godot editor version mismatch")
    for config in ("ExportRelease", "Debug"):
        subprocess.run(["dotnet", "build", "AssetSmoke.csproj", "-c", config, "--nologo"],
                       cwd=SAMPLE, check=True)
    verify(editor, "Marker.tscn")
    with tempfile.TemporaryDirectory() as temp:
        folder = Path(temp)
        pack = folder / "marker.pck"
        shutil.copyfile(SAMPLE / "Marker.tscn", folder / "PackedMarker.tscn")
        subprocess.run([editor, "--headless", "--script", PACKER, "--", folder, pack, "PackedMarker.tscn"],
                       cwd=folder, timeout=60, check=True)
        verify(editor, "PackedMarker.tscn", "--", pack)


if __name__ == "__main__":
    main()
