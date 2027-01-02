"""Serve a single DDove WebGL output on a temporary loopback port."""
import argparse
import http.server
import json
from pathlib import Path
import shutil
import sys
import threading
from urllib.parse import urlsplit

from build_channels import PLATFORMS

TYPES = {".html": "text/html; charset=utf-8", ".js": "text/javascript; charset=utf-8",
         ".json": "application/json", ".wasm": "application/wasm", ".pck": "application/octet-stream"}


def create_server(build):
    report = json.loads((build / "report.json").read_text(encoding="utf-8"))
    target = report["target"]
    if PLATFORMS.get(target, {}).get("adapter") != "browser":
        raise ValueError("请选择 WebGL 构建")
    site = (build / target).resolve(strict=True)
    files = {}
    for key in report["artifacts"]:
        if not key.startswith(target + "/"):
            continue
        path = (build / key).resolve(strict=True)
        if not path.is_relative_to(site) or path.suffix not in TYPES or not path.is_file():
            raise ValueError(f"无效的网页产物 {key}")
        files[key[len(target):]] = path
    files["/"] = files["/index.html"]

    class Handler(http.server.BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def do_GET(self):
            if self.headers.get("Host") != f"127.0.0.1:{self.server.server_port}":
                return self.send_error(403)
            file = files.get(urlsplit(self.path).path)
            if not file or not file.is_file():
                return self.send_error(404)
            self.send_response(200)
            self.send_header("Content-Type", TYPES[file.suffix])
            self.send_header("Content-Length", str(file.stat().st_size))
            self.send_header("Cache-Control", "no-store")
            self.send_header("X-Content-Type-Options", "nosniff")
            self.end_headers()
            try:
                with file.open("rb") as src:
                    shutil.copyfileobj(src, self.wfile)
            except ConnectionError:
                pass

    return http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path, help="Build directory containing report.json")
    parser.add_argument("--parent", action="store_true", help="Stop when the parent closes stdin")
    opts = parser.parse_args()
    with create_server(opts.build.resolve()) as server:
        print(f"http://127.0.0.1:{server.server_port}/", flush=True)
        if opts.parent:
            def monitor():
                sys.stdin.buffer.read(1)
                server.shutdown()
            threading.Thread(target=monitor, daemon=True).start()
        try:
            server.serve_forever(poll_interval=0.2)
        except KeyboardInterrupt:
            pass


if __name__ == "__main__":
    try:
        main()
    except (KeyError, ValueError, OSError) as exc:
        sys.exit(str(exc))
