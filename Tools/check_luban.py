"""Verify the checked-in client data and an independent server build."""
import base64
import re
import subprocess

import godot
from luban import SAMPLE, generate


def main():
    client = SAMPLE / "Client"
    server = SAMPLE / "Output/Luban/server"
    generate(SAMPLE, check=True)
    generate(SAMPLE, "server")
    text = (client / "Assets/Config/Tables.tres").read_text(encoding="utf-8")
    data = base64.b64decode(re.search(r'PackedByteArray\("([^"]+)"\)', text)[1], validate=True)
    if (b"SERVER_ONLY_MARKER" in data or b"SERVER_ONLY_MARKER" not in (server / "Data/tbmarker.bytes").read_bytes()
            or "ServerNote" in (client / "Generated/Luban/Marker.cs").read_text(encoding="utf-8")
            or "Label" in (server / "Generated/Luban/Marker.cs").read_text(encoding="utf-8")):
        raise SystemExit("Client/server field isolation failed")
    subprocess.run(["dotnet", "run", "--project", SAMPLE / "Server", "--", server / "Data"],
                   check=True, timeout=120)
    editor = godot.install()
    for config in ("ExportRelease", "Debug"):
        subprocess.run(["dotnet", "build", "LubanSmoke.csproj", "-c", config, "--nologo"],
                       cwd=client, check=True, timeout=120)
    result = subprocess.run([editor, "--headless", "--path", client, "--quit-after", "180"],
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            encoding="utf-8", errors="replace", timeout=60)
    print(result.stdout)
    if result.returncode or "ERROR:" in result.stdout or "DDOVE_LUBAN_OK" not in result.stdout.splitlines():
        raise SystemExit("Luban client check failed")


if __name__ == "__main__":
    main()
