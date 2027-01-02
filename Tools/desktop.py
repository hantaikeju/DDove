"""Build and start DDove WPF tools with the workspace SDK, independent of the shell's cwd."""
import argparse
from contextlib import redirect_stdout, redirect_stderr
import subprocess
import sys

import dotnet11
import workspace_env

ROOT = dotnet11.ROOT
# Launcher name -> WPF project and assembly suffix, description, icon in Desktop/.
TOOLS = {
    "LubanEditor": ("LubanEditor", "Luban Editor", "LubanEditor.ico"),
    "BuildCenter": ("BuildCenter", "DDove Build Center", "BuildCenter.ico"),
    "DDoveHub": ("Versions", "DDove Hub", "DDove.ico"),
}


def launch(name, args=(), *, log=None):
    if name not in TOOLS:
        raise ValueError("Unknown desktop tool")
    project = TOOLS[name][0]
    folder = ROOT / "Tools" / project
    workspace_env.prepare()
    env = dotnet11.install()
    subprocess.run([dotnet11.EXE, "build", folder, "-c", "Release", "--nologo"],
                   env=env, cwd=ROOT, check=True, stdout=log, stderr=subprocess.STDOUT if log else None)
    exe = folder / "bin/studio/Release/net11.0-windows" / f"DDove.{project}.exe"
    subprocess.Popen([exe, *args], env=env, cwd=ROOT, close_fds=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--windowed", action="store_true")
    parser.add_argument("tool", choices=TOOLS)
    parser.add_argument("args", nargs=argparse.REMAINDER)
    options = parser.parse_args()
    try:
        if options.windowed:
            path = ROOT / "Output" / f"{options.tool}.log"
            path.parent.mkdir(exist_ok=True)
            with path.open("w", encoding="utf-8", buffering=1) as log, redirect_stdout(log), redirect_stderr(log):
                try:
                    launch(options.tool, options.args, log=log)
                except (ValueError, OSError, subprocess.CalledProcessError, SystemExit) as exc:
                    print(exc)
                    raise
        else:
            launch(options.tool, options.args)
    except (ValueError, OSError, subprocess.CalledProcessError) as exc:
        sys.exit(str(exc))
