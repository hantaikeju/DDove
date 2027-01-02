"""Run a packaged WebGL page in headless Edge with a temporary profile."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import time

ROOT = Path(__file__).resolve().parents[4]
sys.path.insert(0, str(ROOT / "Tools"))
from preview_web import create_server
from build_channels import PLATFORMS

# Forward log messages only in this isolated HTTP response. Hold the page load
# until the expected frame so Edge can capture the actual canvas.
OBSERVER = """<script>
for (const method of ['log', 'error']) {
    const original = console[method].bind(console);
    console[method] = (...args) => {
        original(...args);
        fetch('/observe', {method:'POST', body:args.join(' ')});
    };
}
addEventListener('error', e => console.error('JS_ERROR', e.message), true);
addEventListener('unhandledrejection', e => console.error('JS_ERROR', e.reason));
new MutationObserver(() => {
    const overlay = document.querySelector('#loading');
    if (!overlay.hidden && !overlay.querySelector('button').hidden)
        console.log('WEB_EXIT', overlay.querySelector('#status').textContent);
}).observe(document.querySelector('#loading'), {subtree:true, attributes:true, childList:true});
</script><img hidden src="/hold">
"""


def check(build, browser, expected, screenshot):
    report = json.loads((build / "report.json").read_text(encoding="utf-8"))
    if PLATFORMS.get(report["target"], {}).get("adapter") != "browser":
        raise ValueError("Expected a browser build")
    site = build / report["target"]
    if not expected:
        if report["project"] != "AssetSmoke":
            raise ValueError("Specify a project startup marker with --expect")
        expected = ["DDOVE_UI_BINDINGS_OK", "DDOVE_UI_TWEEN_OK", "DDOVE_ASSET_OK", "WEB_EXIT 游戏已结束"]
    required = ["WebGL 2.0", "LEANCLR_GODOT_READY", *expected]
    if report["project"] == "AssetSmoke" and "channel" in report:
        required.append(f"DDOVE_BUILD {report['target']} {report['channel']}")
    failures = ["ERROR:", "FATAL", "JS_ERROR", "FAILED", "WEB_EXIT 游戏退出"]
    messages = []
    done = threading.Event()
    page = (site / "index.html").read_text(encoding="utf-8").replace(
        '<script src="index.js">', OBSERVER + '<script src="index.js">').encode("utf-8")

    with create_server(build) as server:
        host = f"127.0.0.1:{server.server_port}"
        url = "http://" + host

        class Observer(server.RequestHandlerClass):
            def do_GET(self):
                if self.headers.get("Host") != host:
                    return self.send_error(403)
                if self.path == "/hold":
                    done.wait(65)
                    time.sleep(2)
                    self.send_response(200)
                    self.send_header("Content-Type", "image/svg+xml")
                    self.end_headers()
                    self.wfile.write(b'<svg xmlns="http://www.w3.org/2000/svg" width="1" height="1"/>')
                elif self.path == "/":
                    self.send_response(200)
                    self.send_header("Content-Type", "text/html; charset=utf-8")
                    self.end_headers()
                    self.wfile.write(page)
                else:
                    super().do_GET()

            def do_POST(self):
                if self.path != "/observe" or self.headers.get("Origin") != url:
                    return self.send_error(403)
                line = self.rfile.read(min(16384, int(self.headers["Content-Length"]))).decode("utf-8", "replace")
                print(line, flush=True)
                messages.append(line)
                self.send_response(204)
                self.end_headers()
                if any(f in line for f in failures) or all(r in "\n".join(messages) for r in required):
                    done.set()

        server.RequestHandlerClass = Observer
        threading.Thread(target=server.serve_forever, daemon=True).start()
        try:
            with tempfile.TemporaryDirectory(dir=build.parent, ignore_cleanup_errors=True) as profile:
                frame = Path(profile) / "frame.png"
                subprocess.run([browser, "--headless", "--no-first-run", "--disable-background-networking",
                                "--no-default-browser-check", "--user-data-dir=" + profile, "--window-size=1280,720",
                                "--screenshot=" + str(frame), url], timeout=90, check=True,
                               creationflags=subprocess.CREATE_NO_WINDOW)
                done.wait(68)
                for _ in range(100):
                    if frame.exists() and frame.stat().st_size:
                        break
                    time.sleep(0.1)
                if screenshot:
                    screenshot.write_bytes(frame.read_bytes())
        finally:
            server.shutdown()
    log = "\n".join(messages)
    if any(f in log for f in failures) or not all(r in log for r in required):
        raise RuntimeError("WebGL startup failed or missing markers: " + str([r for r in required if r not in log]))
    print("DDOVE_WEBGL_OK")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("--browser", type=Path, default=Path(os.environ["ProgramFiles(x86)"]) /
                        "Microsoft/Edge/Application/msedge.exe")
    parser.add_argument("--expect", action="append")
    parser.add_argument("--screenshot", type=Path)
    opts = parser.parse_args()
    check(opts.build.resolve(), opts.browser, opts.expect, opts.screenshot)
