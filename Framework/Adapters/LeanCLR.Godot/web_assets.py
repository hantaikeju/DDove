"""Pack the existing .NET 10 AssetSmoke build with a compatible LeanCLR Wasm32 template."""
import argparse
import json
import os
from pathlib import Path
import sys
import tempfile
from zipfile import ZipFile

from check import GODOT_REV, ROOT, verify
from player import pack, stage

sys.path.insert(0, str(ROOT / "Tools"))
import assets
import godot
import minigame_packs

PROBE = ROOT / "Output/MiniGameProbe"
TEMPLATE = "godot.web.template_release.wasm32.nothreads.leanclr_m3.mono.zip"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--template", type=Path, default=PROBE / "stage/extern/godot/bin" / TEMPLATE)
    parser.add_argument("--packs", action="store_true", help="Also build two separate texture packs for mini-game tests")
    args = parser.parse_args()
    if not args.template.is_file():
        parser.error("Supply a Godot 4.8 LeanCLR single-thread Web template with --template")
    out = ROOT / "Output/LeanCLR.Godot"
    sample = assets.SAMPLE
    inputs = out / "build/m1/managed-inputs.json"
    if not inputs.is_file() or json.loads(inputs.read_text(encoding="utf-8"))["sample"] != str(sample):
        parser.error("Build the .NET 10 sample first with build.py --assets")
    upstream, _, _ = verify()
    spec = json.loads((out / "dependencies.json").read_text(encoding="utf-8"))
    if (spec["godot"]["commit"] != GODOT_REV or spec["leanclr"] != upstream["leanclr"]
            or spec["corelib"] != upstream["corelib"]):
        parser.error("Managed build and DDove pins differ. Rebuild with build.py --assets")
    bcl = Path(os.environ["ProgramFiles(x86)"]) / "dotnet/shared/Microsoft.NETCore.App" / spec["corelib"]["version"]
    target = PROBE / "AssetSmoke"
    target.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=out) as temp, ZipFile(args.template) as template:
        game = Path(temp).resolve()
        manifest = stage(out, spec, bcl, sample, game, web=True)
        pack(godot.install(), game, target / "index.pck", manifest)
        if args.packs:
            minigame_packs.build(game, PROBE / "AssetPacks", [["res://Icon.tres"], ["res://Badge.tres"]])
        for suffix in ("js", "wasm", "audio.worklet.js", "audio.position.worklet.js"):
            (target / ("index." + suffix)).write_bytes(template.read("godot." + suffix))
    (target / "index.html").write_text("""<!doctype html>
<meta charset="utf-8"><title>DDove AssetSmoke</title>
<pre id="log"></pre><canvas id="canvas" tabindex="0"></canvas>
<script src="index.js"></script>
<script>
function report(...args) {
    document.getElementById('log').textContent += args.join(' ') + '\\n';
    console.log(...args);
}
window.addEventListener('error', event => report('ERROR:', event.message));
window.addEventListener('unhandledrejection', event => report('ERROR:', event.reason));
new Engine({executable: 'index', canvas: document.getElementById('canvas'),
    canvasResizePolicy: 0, onPrint: report, onPrintError: report,
    onExit: code => report('EXIT', code)}).startGame().catch(error => report('ERROR:', error));
</script>
""", encoding="utf-8")
    print(f"Packaged AssetSmoke under {target}. Serve via localhost to run the Web test.")


if __name__ == "__main__":
    main()
