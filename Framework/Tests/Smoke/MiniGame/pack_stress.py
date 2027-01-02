"""Compare unlimited retention with a bounded idle PCK budget using real, temporary PNG imports."""
import argparse
import http.server
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import threading
import time

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[3]
sys.path.insert(0, str(ROOT / "Tools"))
import godot
from minigame_packs import digest

WEB = ROOT / "Output/MiniGameProbe/AssetSmoke"
PACKS = ROOT / "Framework/Adapters/LeanCLR.Godot/minigame-packs.js"


def prepare(work, source, limit):
    editor = godot.install()
    images = work / "Images"
    images.mkdir()
    inputs = sorted(p for p in source.rglob("*.png") if p.is_file() and not p.is_symlink())[:limit]
    if len(inputs) < 4:
        raise ValueError("At least four PNGs required")
    for i, path in enumerate(inputs):
        shutil.copyfile(path, images / f"{i}.png")
    (work / "project.godot").write_text('config_version=5\n[application]\nconfig/name="PackStress"\n')
    for args in (["--import"], ["--script", HERE / "pack_stress.gd", "--", str(len(inputs))]):
        subprocess.run([editor, "--headless", "--path", work, *args], cwd=work, check=True,
                       stdout=subprocess.DEVNULL, timeout=300)
    routes, files = {}, {}
    for i in range(len(inputs)):
        pack = work / f"{i}.pck"
        key = digest(pack)
        routes[f"res://Images/{i}.png"] = dict(hash=key, size=pack.stat().st_size)
        files[f"/{key}.pck"] = pack
    return routes, files


def run(work, browser, files, routes, budget):
    done = threading.Event()
    result = {}
    html = (HERE / "pack_stress.html").read_text(encoding="utf8").replace(
        "__ROUTES__", json.dumps(routes)).replace("__BUDGET__", str(budget)).encode()

    class Handler(http.server.BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def do_GET(self):
            if self.headers.get("Host") != host:
                return self.send_error(403)
            if self.path == "/hold":
                done.wait(160)
                time.sleep(0.5)
                self.send_response(204)
                self.end_headers()
                return
            if self.path != "/" and self.path not in files:
                return self.send_error(404)
            data = html if self.path == "/" else files[self.path].read_bytes()
            mime = {".js": "text/javascript", ".wasm": "application/wasm", "": "text/html"}
            self.send_response(200)
            self.send_header("Content-Type", mime.get(Path(self.path).suffix, "application/octet-stream"))
            self.send_header("Cache-Control", "no-store")
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(data)

        def do_POST(self):
            if self.path != "/result" or self.headers.get("Origin") != url:
                return self.send_error(403)
            result.update(json.loads(self.rfile.read(min(int(self.headers["Content-Length"]), 16384))))
            self.send_response(204)
            self.end_headers()
            done.set()

    with http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server:
        host = f"127.0.0.1:{server.server_port}"
        url = "http://" + host
        threading.Thread(target=server.serve_forever, daemon=True).start()
        try:
            subprocess.run([browser, "--headless", "--disable-background-networking", "--no-first-run",
                            "--no-default-browser-check", "--user-data-dir=" + str(work / f"profile-{budget}"),
                            "--screenshot=" + str(work / "frame.png"), url], timeout=180, check=True,
                           creationflags=subprocess.CREATE_NO_WINDOW)
            # On Windows Edge can hand off to another process before the page has finished.
            done.wait(165)
            time.sleep(4)
        finally:
            server.shutdown()
    print(json.dumps(result), flush=True)
    if not result.get("ok") or result["remaining"] or len(result["rounds"]) != 2:
        raise RuntimeError("Web pack stress failed")
    if result["cached"] != [0, 1, 1, 0]:
        raise RuntimeError("Texture references survived provider release")
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("images", type=Path)
    parser.add_argument("--count", type=int, default=128)
    parser.add_argument("--mib", type=int, default=16)
    parser.add_argument("--browser", type=Path, default=Path("C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe"))
    args = parser.parse_args()
    if not 4 <= args.count <= 4096 or args.mib < 0:
        parser.error("Expected 4 to 4096 textures and nonnegative budget")
    if 'Module["ddoveUnmount"]' not in (WEB / "index.js").read_text(encoding="utf8"):
        parser.error("Build AssetSmoke with the DDove Web pack patch first")
    with tempfile.TemporaryDirectory(dir=WEB.parent, prefix="pack-stress-") as directory:
        work = Path(directory)
        routes, files = prepare(work, args.images, args.count)
        total = sum(file.stat().st_size for file in files.values())
        budget = args.mib * 1024 * 1024
        if total <= budget:
            raise ValueError("Choose a smaller --mib or more images to exercise eviction")
        print(f"Imported {len(routes)} textures, {total} bytes, budget {budget}", flush=True)
        files.update({"/" + file.name: file for file in WEB.glob("index.*") if file.suffix in (".wasm", ".js", ".pck")})
        files["/packs.js"] = PACKS
        reference = run(work, args.browser, files, routes, total)
        bounded = run(work, args.browser, files, routes, budget)
        if reference["rounds"] != [total, total] or max(bounded["rounds"]) > max(budget, routes["res://Images/0.png"]["size"]):
            raise RuntimeError("Unexpected MEMFS retention")
    print("DDOVE_PACK_STRESS_PASS")


if __name__ == "__main__":
    main()
