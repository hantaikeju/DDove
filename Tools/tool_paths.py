"""Workspace-only Python, optional Node.js and PATH selection for Windows."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys

from workspace_env import LOCAL, ROOT, toolchain

CONFIG = LOCAL / "paths.json"


def initialize():
    """Record the active Python installation once. Never reset user choices."""
    CONFIG.parent.mkdir(parents=True, exist_ok=True)
    if CONFIG.exists():
        return
    node = shutil.which("node.exe")
    data = {"python": Path(sys.executable).as_posix(),
            "node": Path(node).as_posix() if node else "", "path": []}
    try:
        with CONFIG.open("x", encoding="utf-8", newline="\n") as file:
            json.dump(data, file, ensure_ascii=False, indent=2)
            file.write("\n")
    except FileExistsError:
        pass


def environment(base, config=CONFIG, *, root=ROOT, strict=False):
    """Return overrides only, without mutating the shell or machine."""
    data = json.loads(config.read_text(encoding="utf-8-sig")) if config.exists() else {}
    if not isinstance(data, dict) or data.keys() - {"python", "node", "path"}:
        raise ValueError(f"{config}: expected python, node and path")
    extra = data.get("path", [])
    if not isinstance(extra, list):
        raise ValueError(f"{config}: path must be an array of directories")

    def location(value):
        if not isinstance(value, str) or not value.strip() or os.pathsep in value or '"' in value:
            raise ValueError(f"{config}: invalid path {value!r}")
        return Path(os.path.abspath(root / value))

    def executable(name, fallback):
        value = data.get(name, "")
        if value == "":
            return fallback
        path = location(value)
        if path.name.lower() != name + ".exe" or not path.is_file():
            if strict or name == "python":
                raise ValueError(f"{config}: invalid {name}.exe: {path}")
            print(f"Skipping unavailable {name}: {path}", file=sys.stderr)
            return None
        return path

    python = executable("python", Path(sys.executable))
    node = executable("node", None)
    folders = [python.parent]
    sdk = root / ".local/tools" / ("dotnet-" + toolchain()["net10"]["sdk"])
    if (sdk / "dotnet.exe").is_file():
        folders.append(sdk)
    if node:
        folders.append(node.parent)
    scripts = python.parent / "Scripts"
    if scripts.is_dir():
        folders.append(scripts)
    for value in extra:
        folder = location(value)
        if not folder.is_dir():
            if strict:
                raise ValueError(f"{config}: missing directory: {folder}")
            print(f"Skipping unavailable directory: {folder}", file=sys.stderr)
            continue
        folders.append(folder)

    # Preserve inherited order and avoid growing PATH on every child launch.
    paths = {}
    for entry in [*map(str, folders), *base.get("PATH", "").split(os.pathsep)]:
        if entry:
            paths.setdefault(os.path.normcase(os.path.normpath(entry)), entry)
    return {"DDOVE_PYTHON": str(python), "PATH": os.pathsep.join(paths.values())}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("init", "check", "json"), default="check", nargs="?")
    action = parser.parse_args().action
    if action == "init":
        initialize()
    settings = environment(os.environ, strict=True)
    if action == "json":
        print(json.dumps(settings))
        return
    env = dict(os.environ, **settings)
    print(CONFIG)
    python = settings["DDOVE_PYTHON"]
    probe = "import sys; print(sys.version.split()[0]); sys.exit(sys.version_info < (3, 10))"
    version = subprocess.check_output([python, "-c", probe], env=env, text=True).strip()
    print(f"Python {version}  {python}")
    node = shutil.which("node.exe", path=settings["PATH"])
    if node:
        version = subprocess.check_output([node, "--version"], env=env, text=True).strip()
        print(f"Node.js {version}  {node}")
    else:
        print("Node.js: not installed (optional)")


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, subprocess.CalledProcessError) as exc:
        sys.exit(str(exc))
